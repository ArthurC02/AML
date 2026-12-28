using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Documents;

public delegate void FetchEnded(DocumentTaskOrder order, string outcome);

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services, one for each step of the task")]
public sealed class DocumentWork(IDocumentTasks tasks, PageFetcher fetcher, IFactStore facts, BatchOptions options, TimeProvider clock, FetchEnded? fetchEnded = null)
{
    public const string DocumentNotWritten = "DOCUMENT_NOT_WRITTEN";

    public const int JudgmentAttempts = 100;

    public async Task<JobOutcome> RunAsync(DocumentTaskOrder order, int retryCount, int attemptsAllowed, CancellationToken ct)
    {
        var last = retryCount + 1 >= attemptsAllowed;
        var due = clock.GetUtcNow() + options.Timeout;
        using var deadline = new CancellationTokenSource(options.Timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        JobOutcome? outcome = null;
        try
        {
            outcome = await CompleteAsync(order, last, due, linked.Token).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception e) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            outcome = await FailedAsync(order, Code(e), last, ct).ConfigureAwait(false);
        }
        finally
        {
            Count(outcome, last, released: ct.IsCancellationRequested);
        }
        return outcome;
    }

    private static void Count(JobOutcome? outcome, bool last, bool released)
    {
        if (outcome is JobOutcome.DeadLetter dead) JobTelemetry.Failed(dead.Code, deadLetter: true);
        else if (outcome is JobOutcome.Retry retry) JobTelemetry.Failed(retry.Code, deadLetter: last && retry.Code != JudgmentProblems.SourceClosed);
        else if (outcome is not null) JobTelemetry.Ended("SUCCEEDED");
        else if (released) JobTelemetry.Ended("RELEASED");
    }

    private async Task<JobOutcome> CompleteAsync(DocumentTaskOrder order, bool last, DateTimeOffset due, CancellationToken ct)
    {
        var found = await tasks.ClaimAsync(order, ct).ConfigureAwait(false);
        if (found.Step == DocumentStep.NotWritten) return new JobOutcome.Retry(DocumentNotWritten);
        if (found is { Step: DocumentStep.Fetch, Stored: { JobId: { } jobId } pending })
        {
            await fetcher.FetchAsync(new PageJob(order.DocumentId, pending.Record.Url), new(jobId, last, due, () => Task.CompletedTask), ct).ConfigureAwait(false);
            found = await tasks.ClaimAsync(order, ct).ConfigureAwait(false);
            fetchEnded?.Invoke(order, found.Stored is { Record: var ended } ? ended.Problem ?? EnumCodes.Code(ended.Status) : EnumCodes.Code(found.Step));
        }
        if (found is { Step: DocumentStep.Facts, Stored.Record: { FetchedAt: { } readAt } document })
        {
            await facts.AppendAsync(document, readAt, ct).ConfigureAwait(false);
            await tasks.FactsWrittenAsync(order, readAt, ct).ConfigureAwait(false);
        }
        if (found is { Step: DocumentStep.Withdraw, Stored.Record: { FetchedAt: { } removedAt } withdrawn })
        {
            await facts.RemoveAsync(withdrawn, removedAt, ct).ConfigureAwait(false);
            await tasks.WithdrawAsync(order, ct).ConfigureAwait(false);
        }
        await tasks.FinishAsync(order, ct).ConfigureAwait(false);
        return new JobOutcome.Done();
    }

    private async Task<JobOutcome> FailedAsync(DocumentTaskOrder order, string problem, bool last, CancellationToken ct)
    {
        if (!last || problem == JudgmentProblems.SourceClosed || !await tasks.FailAsync(order, problem, ct).ConfigureAwait(false)) return new JobOutcome.Retry(problem);
        fetchEnded?.Invoke(order, problem);
        await tasks.FinishAsync(order, ct).ConfigureAwait(false);
        return new JobOutcome.DeadLetter(problem);
    }

    private string Code(Exception e)
    {
        if (fetcher.Outcome(e) is JobOutcome.Retry retry) return retry.Code;
        return e is OperationCanceledException ? JobOutcome.Timeout : JobOutcome.ExceptionCode(e);
    }
}

public sealed class DocumentSweeper(IDocumentStore store, IDocumentTasks tasks, TimeProvider clock)
{
    public async Task<DocumentSweep> SweepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var strays = await store.RemoveExpiredAsync(now - DocumentReceiver.TransientFor, ct).ConfigureAwait(false);
        var swept = await tasks.SweepAsync(new(now - IDocumentTasks.StrandedAfter, now - DocumentReceiver.MaxAge), JobOutcome.LeaseExpired, ct).ConfigureAwait(false);
        if (swept.Failed > 0) JobTelemetry.Failed(JobOutcome.LeaseExpired, deadLetter: true, swept.Failed);
        return swept with { Skipped = swept.Skipped + strays };
    }
}
