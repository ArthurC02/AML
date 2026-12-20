using Aml.Core.SharedKernel.Ids;
using Microsoft.Data.Sqlite;

namespace Aml.Infra.Jobs;

/// <summary>A store whose rows wait behind its jobs: it runs its own statements in the job store's write that dead-letters
/// or reruns them, so the queue names no owner's table (pipeline-api-and-batch.md#sql-catalog).</summary>
public interface IJobOwner
{
    /// <summary>Its rows still waiting behind a job now in DEAD_LETTER, failed with the job's error code.</summary>
    Task FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct);

    /// <summary>Before the batch's dead jobs leave DEAD_LETTER: its rows failed behind them, waiting again.</summary>
    Task RequeueRerunAsync(SqliteConnection c, SqliteTransaction tx, BatchId batchId, CancellationToken ct) => Task.CompletedTask;
}
