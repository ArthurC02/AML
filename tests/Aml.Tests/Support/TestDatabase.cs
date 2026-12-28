using Aml.Infra.Persistence;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests;

public sealed class TestDatabase : IDisposable
{
    private static readonly Lazy<string> Template = new(() =>
    {
        var path = NewPath();
        new SqliteDatabase(ConnectionStringFor(path)).Upgrade();
        using (var c = new SqliteConnection(ConnectionStringFor(path)))
        {
            c.Execute(FirstJobs.Triggers);
            SqliteConnection.ClearPool(c);
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => File.Delete(path);
        return path;
    });

    public TestDatabase()
    {
        File.Copy(Template.Value, Path);
        Db = new SqliteDatabase(ConnectionString);
    }

    public string Path { get; } = NewPath();
    public string ConnectionString => ConnectionStringFor(Path);
    public SqliteDatabase Db { get; }

    public static string ConnectionStringFor(string path) => $"Data Source={path}";

    public static string NewPath() => System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"aml-test-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        using (var c = new SqliteConnection(ConnectionString)) SqliteConnection.ClearPool(c);
        foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(Path + suffix);
    }
}
