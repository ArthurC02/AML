using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IDocumentTasks
{
    static readonly TimeSpan StrandedAfter = TimeSpan.FromMinutes(5);

    Task<DocumentProgress> ClaimAsync(DocumentTaskOrder order, CancellationToken ct);

    Task FactsWrittenAsync(DocumentTaskOrder order, DateTimeOffset readAt, CancellationToken ct);

    Task WithdrawAsync(DocumentTaskOrder order, CancellationToken ct);

    Task<bool> FailAsync(DocumentTaskOrder order, string problem, CancellationToken ct);

    Task FinishAsync(DocumentTaskOrder order, CancellationToken ct);

    Task<DocumentSweep> SweepAsync(SweepCutoffs cutoffs, string problem, CancellationToken ct);
}

public sealed record SweepCutoffs(DateTimeOffset MarkedBefore, DateTimeOffset GivenUpBefore);

public enum DocumentStep { NotWritten, Superseded, Fetch, Facts, Withdraw, Finish }

public sealed record DocumentProgress(DocumentStep Step, DocumentUnderJob? Stored = null);

public sealed record DocumentAsker(string? Caller, string? RequestId);

public sealed record DocumentTaskOrder(DocumentId DocumentId, long Marker, bool Judgment = false, DocumentAsker? Asker = null);

public sealed record DocumentSweep(int Queued, int Failed, int Removed, int Skipped = 0);
