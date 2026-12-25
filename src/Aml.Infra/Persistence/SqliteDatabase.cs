using System.Collections.Concurrent;
using Aml.Core.SharedKernel;
using Aml.Services.Ports;
using Dapper;
using DbUp;
using Microsoft.Data.Sqlite;

namespace Aml.Infra.Persistence;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The writer slot lives as long as the database and never creates a wait handle.")]
public sealed class SqliteDatabase
{
    public const int SqliteUniqueViolation = 2067;
    public const int SqlitePrimaryKeyViolation = 1555;

    private const string WriteSavepoint = "write";

    private readonly string _connectionString;
    private readonly ConcurrentQueue<PendingWrite> _pending = new();
    private readonly SemaphoreSlim _writer = new(1, 1);

    public SqliteDatabase(string connectionString)
    {
        _connectionString = connectionString;
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public SqlCatalog Sql { get; } = SqlCatalog.Load("sqlite");

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct).ConfigureAwait(false);
        await c.ExecuteAsync(Sql["System.OpenConnection"]).ConfigureAwait(false);
        return c;
    }

    public async Task<T> WriteAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> write, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        T result = default!;
        var pending = new PendingWrite(async (c, tx) => result = await write(c, tx).ConfigureAwait(false), durable: !WriteDurability.IsReplayable);
        _pending.Enqueue(pending);
        await _writer.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await (pending.Done.Task.IsCompleted ? Task.CompletedTask : CommitPendingAsync()).ConfigureAwait(false);
        }
        finally
        {
            _writer.Release();
        }
        await pending.Done.Task.ConfigureAwait(false);
        return result;
    }

    private sealed class PendingWrite(Func<SqliteConnection, SqliteTransaction, Task> write, bool durable)
    {
        public Func<SqliteConnection, SqliteTransaction, Task> Write { get; } = write;

        public bool Durable { get; } = durable;

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Exception?> RunAsync(SqliteConnection c, SqliteTransaction tx)
        {
            Exception? failure = null;
            tx.Save(WriteSavepoint);
            try
            {
                await Write(c, tx).ConfigureAwait(false);
            }
#pragma warning disable CA1031
            catch (Exception e)
#pragma warning restore CA1031
            {
                failure = e;
                Undo(tx, e);
            }
            tx.Release(WriteSavepoint);
            return failure;
        }

        public void Settle(Exception? failure)
        {
            if (failure is null) Done.TrySetResult();
            else Done.TrySetException(failure);
        }

        private static void Undo(SqliteTransaction tx, Exception cause)
        {
            try
            {
                tx.Rollback(WriteSavepoint);
            }
            catch (SqliteException)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(cause);
            }
        }
    }

    private async Task CommitPendingAsync()
    {
        var batch = new List<PendingWrite>();
        while (_pending.TryDequeue(out var next)) batch.Add(next);
        var failures = await CommitBatchAsync(batch).ConfigureAwait(false);
        for (var i = 0; i < batch.Count; i++) batch[i].Settle(failures[i]);
    }

    private async Task<Exception?[]> CommitBatchAsync(List<PendingWrite> batch)
    {
        var failures = new Exception?[batch.Count];
        try
        {
            await RunInOneTransactionAsync(batch, failures).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            Array.Fill(failures, e);
        }
        return failures;
    }

    private async Task RunInOneTransactionAsync(List<PendingWrite> batch, Exception?[] failures)
    {
        await using var c = await OpenAsync(CancellationToken.None).ConfigureAwait(false);
        await c.ExecuteAsync(Sql[batch.Any(w => w.Durable) ? "System.SyncFull" : "System.SyncNormal"]).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(CancellationToken.None).ConfigureAwait(false);
        for (var i = 0; i < batch.Count; i++) failures[i] = await batch[i].RunAsync(c, tx).ConfigureAwait(false);
        await tx.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public void Upgrade()
    {
        RefuseDatabaseOfAnotherFormat();
        var result = DeployChanges.To.SqliteDatabase(_connectionString)
            .WithScriptsEmbeddedInAssembly(typeof(SqliteDatabase).Assembly, n => n.Contains(".Scripts.Sqlite.", StringComparison.Ordinal))
            .WithTransaction()
            .LogToNowhere()
            .Build()
            .PerformUpgrade();
        if (!result.Successful) throw new InvalidOperationException("Database upgrade failed", result.Error);
        EnableWriteAheadLog();
    }

    private void RefuseDatabaseOfAnotherFormat()
    {
        using var existing = new SqliteConnection(_connectionString);
        existing.Open();
        var version = existing.ExecuteScalar<long>(Sql["System.FormatVersion"]);
        var used = existing.ExecuteScalar<long>(Sql["System.TableCount"]) > 0;
        if (used && version != StoredFormat.Version)
            throw new InvalidOperationException(
                $"The database holds format {version}; this release reads only format {StoredFormat.Version}. Delete the database file with its -wal and -shm files and restart.");
    }

    private void EnableWriteAheadLog()
    {
        using var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute(Sql["System.WriteAheadLog"]);
    }
}
