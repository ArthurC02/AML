using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Pages;

public sealed class PageWork(IPageTasks tasks, PageFetcher fetcher, IFactStore facts, BatchOptions options, TimeProvider clock)
{
    public const string PageNotWritten = "PAGE_NOT_WRITTEN";

    /// <summary>The attempts of the judgments' queue (cloud-platform.md#collection): several nights of them, as most are spent at a closed source.</summary>
    public const int JudgmentAttempts = 100;

    public async Task<JobOutcome> RunAsync(PageTaskOrder order, int retryCount, int attemptsAllowed, CancellationToken ct)
    {
        var last = retryCount + 1 >= attemptsAllowed;
        try
        {
            var outcome = await AttemptAsync(order, last, ct).ConfigureAwait(false);
            Count(outcome, last);
            return outcome;
        }
        catch when (ct.IsCancellationRequested)
        {
            JobTelemetry.Ended("RELEASED");
            throw;
        }
    }

    // As the job table counts one (JobOutcomeRecorder): an attempt that fails with none left is a dead letter.
    private static void Count(JobOutcome outcome, bool last)
    {
        if (outcome is JobOutcome.DeadLetter dead) JobTelemetry.Failed(dead.Code, deadLetter: true);
        // The sweep queues a judgment's work again after a last attempt at a closed source.
        else if (outcome is JobOutcome.Retry retry) JobTelemetry.Failed(retry.Code, deadLetter: last && retry.Code != JudgmentProblems.SourceClosed);
        else JobTelemetry.Ended("SUCCEEDED");
    }

    private async Task<JobOutcome> AttemptAsync(PageTaskOrder order, bool last, CancellationToken ct)
    {
        var due = clock.GetUtcNow() + options.Timeout;
        using var deadline = new CancellationTokenSource(options.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await CompleteAsync(order, last, due, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // any failure is the attempt's, told by its code; the caller's own cancellation passes
        catch (Exception e) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return last && Code(e) != JudgmentProblems.SourceClosed && await GiveUpAsync(order, Code(e), ct).ConfigureAwait(false) ? new JobOutcome.DeadLetter(Code(e)) : new JobOutcome.Retry(Code(e));
        }
    }

    private async Task<JobOutcome> CompleteAsync(PageTaskOrder order, bool last, DateTimeOffset due, CancellationToken ct)
    {
        var found = await tasks.ClaimAsync(order, ct).ConfigureAwait(false);
        if (found.Step == PageStep.NotWritten) return new JobOutcome.Retry(PageNotWritten);
        if (found is { Step: PageStep.Fetch, Stored: { JobId: { } jobId } pending })
        {
            await fetcher.FetchAsync(new PageJob(order.PageId, pending.Page.Url), jobId, last, () => Task.CompletedTask, ct, due).ConfigureAwait(false);
            found = await tasks.ClaimAsync(order, ct).ConfigureAwait(false);
        }
        if (found is { Step: PageStep.Facts, Stored.Page: { FetchedAt: { } readAt } page })
        {
            await facts.AppendAsync(page, readAt, ct).ConfigureAwait(false);
            await tasks.FactsWrittenAsync(order, readAt, ct).ConfigureAwait(false);
        }
        // The facts first: a document gone would leave nothing that says whose facts are still to go.
        if (found is { Step: PageStep.Withdraw, Stored.Page: { FetchedAt: { } removedAt } withdrawn })
        {
            await facts.RemoveAsync(withdrawn, removedAt, ct).ConfigureAwait(false);
            await tasks.WithdrawAsync(order, ct).ConfigureAwait(false);
        }
        await tasks.FinishAsync(order, ct).ConfigureAwait(false);
        return new JobOutcome.Done();
    }

    private async Task<bool> GiveUpAsync(PageTaskOrder order, string problem, CancellationToken ct)
    {
        if (!await tasks.FailAsync(order, problem, ct).ConfigureAwait(false)) return false;
        await tasks.FinishAsync(order, ct).ConfigureAwait(false);
        return true;
    }

    private string Code(Exception e) => fetcher.Outcome(e) is JobOutcome.Retry retry ? retry.Code
        : e is OperationCanceledException ? JobOutcome.Timeout
        : JobOutcome.ExceptionCode(e);
}

public sealed class PageSweeper(IPageTasks tasks, TimeProvider clock)
{
    public async Task<PageSweep> SweepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var swept = await tasks.SweepAsync(now - IPageTasks.StrandedAfter, now - PageReceiver.MaxAge, now - PageReceiver.TransientFor, JobOutcome.LeaseExpired, ct).ConfigureAwait(false);
        if (swept.Failed > 0) JobTelemetry.Failed(JobOutcome.LeaseExpired, deadLetter: true, swept.Failed);
        return swept;
    }
}
