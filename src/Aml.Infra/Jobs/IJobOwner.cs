using Aml.Core.SharedKernel.Ids;
using Microsoft.Data.Sqlite;

namespace Aml.Infra.Jobs;

public interface IJobOwner
{
    Task FailDeadLetteredAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct);

    Task RequeueRerunAsync(SqliteConnection c, SqliteTransaction tx, BatchId batchId, CancellationToken ct) => Task.CompletedTask;
}
