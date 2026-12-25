using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IPageTasks
{
    static readonly TimeSpan StrandedAfter = TimeSpan.FromMinutes(5);

    Task<PageProgress> ClaimAsync(PageTaskOrder order, CancellationToken ct);

    Task FactsWrittenAsync(PageTaskOrder order, DateTimeOffset readAt, CancellationToken ct);

    Task WithdrawAsync(PageTaskOrder order, CancellationToken ct);

    Task<bool> FailAsync(PageTaskOrder order, string problem, CancellationToken ct);

    Task FinishAsync(PageTaskOrder order, CancellationToken ct);

    Task<PageSweep> SweepAsync(DateTimeOffset markedBefore, DateTimeOffset givenUpBefore, DateTimeOffset requestedBefore, string problem, CancellationToken ct);
}

public enum PageStep { NotWritten, Superseded, Fetch, Facts, Withdraw, Finish }

public sealed record PageProgress(PageStep Step, PageUnderJob? Stored = null);

public sealed record PageTaskOrder(PageId PageId, long Marker, bool Judgment = false);

public sealed record PageSweep(int Queued, int Failed, int Removed, int Skipped = 0);
