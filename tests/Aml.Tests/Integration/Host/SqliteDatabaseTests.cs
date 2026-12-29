using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(SqliteDatabase))]
public sealed class SqliteDatabaseTests : IDisposable
{
    private readonly TestDatabase _test = new();
    private SqliteDatabase _db => _test.Db;

    public void Dispose() => _test.Dispose();

    [Theory]
    [InlineData(0)]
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
        Assert.Equal($"The database holds format {other}; this release reads only format {StoredFormat.Version}. Delete the database file with its -wal and -shm files and restart.", e.Message);
    }

    [Fact]
    public void A_database_that_is_not_this_systems_is_refused_and_left_as_it_was()
    {
        var path = TestDatabase.NewPath();
        try
        {
            using var c = new SqliteConnection(TestDatabase.ConnectionStringFor(path));
            c.Open();
            c.Execute("CREATE TABLE another (id TEXT NOT NULL PRIMARY KEY); PRAGMA user_version = 17;");

            Assert.Throws<InvalidOperationException>(new SqliteDatabase(TestDatabase.ConnectionStringFor(path)).Upgrade);

            Assert.Equal(["another"], c.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'"));
            Assert.Equal(17L, c.ExecuteScalar<long>("PRAGMA user_version;"));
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
