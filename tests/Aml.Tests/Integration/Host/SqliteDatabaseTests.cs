using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.Host;

/// <summary>The SQLite database itself: the stored format it accepts and its journal mode.</summary>
[Integration(typeof(SqliteDatabase))]
public sealed class SqliteDatabaseTests : IDisposable
{
    private readonly TestDatabase _test = new();
    private SqliteDatabase _db => _test.Db;

    public void Dispose() => _test.Dispose();

    [Theory]
    [InlineData(0)] // tables of no recorded format
    [InlineData(StoredFormat.Version + 1)]
    public void A_database_of_another_format_is_refused_and_this_format_upgrades_again(int other)
    {
        _test.Db.Upgrade();
        using (var c = new SqliteConnection(_test.ConnectionString))
        {
            c.Open();
            Assert.Equal(StoredFormat.Version, c.ExecuteScalar<long>("PRAGMA user_version;"));
            c.Execute($"PRAGMA user_version = {other};");
        }

        var e = Assert.Throws<InvalidOperationException>(_test.Db.Upgrade);
        Assert.Contains("Delete the database file", e.Message, StringComparison.Ordinal);
    }

    // A database made by the scripts the baseline replaced, its journal naming them: refused with what to do, and left as it was.
    [Fact]
    public void A_database_of_the_scripts_before_the_baseline_is_refused_and_left_as_it_was()
    {
        var path = TestDatabase.NewPath();
        try
        {
            using var c = new SqliteConnection(TestDatabase.ConnectionStringFor(path));
            c.Open();
            c.Execute("""
                CREATE TABLE SchemaVersions (SchemaVersionID INTEGER PRIMARY KEY AUTOINCREMENT, ScriptName TEXT NOT NULL, Applied DATETIME NOT NULL);
                INSERT INTO SchemaVersions (ScriptName, Applied) VALUES ('Aml.Infra.Persistence.Scripts.Sqlite.0001_schema.sql', '2026-12-01');
                CREATE TABLE aml_case (case_id TEXT NOT NULL PRIMARY KEY);
                PRAGMA user_version = 17;
                """);

            var e = Assert.Throws<InvalidOperationException>(new SqliteDatabase(TestDatabase.ConnectionStringFor(path)).Upgrade);

            Assert.Equal("The database holds format 17; this release reads only format 18. Delete the database file with its -wal and -shm files and restart.", e.Message);
            Assert.Equal(["aml_case"], c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT IN ('SchemaVersions', 'sqlite_sequence')"));
            Assert.Equal((1L, 17L), (c.ExecuteScalar<long>("SELECT COUNT(*) FROM SchemaVersions"), c.ExecuteScalar<long>("PRAGMA user_version;")));
        }
        finally
        {
            using (var c = new SqliteConnection(TestDatabase.ConnectionStringFor(path))) SqliteConnection.ClearPool(c);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task The_database_runs_in_wal_mode()
    {
        await using var conn = await _db.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Equal("wal", await conn.ExecuteScalarAsync<string>("PRAGMA journal_mode;"));
    }
}
