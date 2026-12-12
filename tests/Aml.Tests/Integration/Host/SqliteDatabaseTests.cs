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
    [InlineData(0)] // an earlier release, before the format was recorded
    [InlineData(11)] // the last version without the MATCH decision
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

    [Fact]
    public async Task The_database_runs_in_wal_mode()
    {
        await using var conn = await _db.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Equal("wal", await conn.ExecuteScalarAsync<string>("PRAGMA journal_mode;"));
    }
}
