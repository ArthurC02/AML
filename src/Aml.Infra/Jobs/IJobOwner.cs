using Microsoft.Data.Sqlite;

namespace Aml.Infra.Jobs;

public interface IJobOwner
{
    Task FailDeadLetteredAsync(SqliteTransaction tx, CancellationToken ct) => Task.CompletedTask;

    Task CaseJobEndedAsync(SqliteTransaction tx, string caseId, CancellationToken ct) => Task.CompletedTask;
}
