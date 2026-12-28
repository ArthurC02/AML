using Aml.Core.SharedKernel;
using Aml.Services.Ports;

namespace Aml.Services.Jobs;

internal sealed class JobOutcomeRecorder(IJobStore queue, BatchOptions options, TimeProvider clock)
{
    public Action<string>? Warn { get; set; }

    public async Task RecordAsync(ClaimedJob job, IJobHandler handler, JobOutcome outcome)
    {
        var unrecorded = outcome is JobOutcome.Done ? await CompletionFailureAsync(job, handler, outcome).ConfigureAwait(false) : outcome;
        if (unrecorded is not null) await WriteAsync(job, unrecorded).ConfigureAwait(false);
    }

    public Task RefuseAsync(ClaimedJob job, string code) => WriteAsync(job, new JobOutcome.DeadLetter(code));

    private async Task WriteAsync(ClaimedJob job, JobOutcome outcome)
    {
        switch (outcome)
        {
            case JobOutcome.Done done:
                await CompleteAsync(job, done).ConfigureAwait(false);
                break;
            case JobOutcome.DeadLetter d:
                await FailAsync(job, d.Code, deadLetter: true).ConfigureAwait(false);
                break;
            case JobOutcome.Retry r:
                await FailAsync(job, r.Code, deadLetter: job.AttemptCount >= options.MaxAttempts).ConfigureAwait(false);
                break;
            case JobOutcome.Defer d:
                await DeferAsync(job, d).ConfigureAwait(false);
                break;
            default:
                throw new System.Diagnostics.UnreachableException($"Job outcome {outcome.GetType().Name} has no record");
        }
    }

    public async Task ReleaseAsync(ClaimedJob job)
    {
        var released = await queue.ReleaseAsync(job.Lease, new JobLimits(options.MaxReleases, options.MaxAttempts), clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
        if (released is null) Warn?.Invoke($"Job {job.JobId}: not released on shutdown, its lease had passed to another worker");
        if (released == JobStatus.DeadLetter) JobTelemetry.Failed(JobOutcome.ReleaseLimit, deadLetter: true);
        else JobTelemetry.Ended("RELEASED");
    }

    public async Task RenewLeaseBeforeWriteAsync(ClaimedJob job, CancellationToken ct)
    {
        if (!await queue.RenewLeaseAsync(job.Lease, clock.GetUtcNow() + options.Lease, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"Job {job.JobId} lost its lease");
    }

    public JobOutcome FailureOutcome(ClaimedJob job, IJobHandler handler, Exception e)
    {
        JobOutcome? outcome;
        try
        {
            outcome = handler.Outcome(e);
        }
#pragma warning disable CA1031
        catch (Exception second)
#pragma warning restore CA1031
        {
            Warn?.Invoke($"Job {job.JobId}: its handler's outcome for {e.GetType().Name} threw {second.GetType().Name}; recorded as a fault");
            return Fault(e);
        }
        if (outcome is JobOutcome.Done) Warn?.Invoke($"Job {job.JobId}: its handler called {e.GetType().Name} done; recorded as a fault");
        return outcome is null or JobOutcome.Done ? Fault(e) : outcome;
    }

    private async Task<JobOutcome?> CompletionFailureAsync(ClaimedJob job, IJobHandler handler, JobOutcome done)
    {
        try
        {
            await WriteAsync(job, done).ConfigureAwait(false);
            return null;
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            return FailureOutcome(job, handler, e);
        }
    }

    private static JobOutcome Fault(Exception e) => e switch
    {
        PlatformRequestRejectedException => new JobOutcome.DeadLetter(JobOutcome.ExceptionCode(e)),
        OperationCanceledException => new JobOutcome.Retry(JobOutcome.Timeout),
        PlatformUnavailableException => new JobOutcome.Retry(PlatformUnavailableException.Code),
        _ => new JobOutcome.Retry(JobOutcome.ExceptionCode(e)),
    };

    private async Task CompleteAsync(ClaimedJob job, JobOutcome.Done done)
    {
        if (!await queue.CompleteAsync(job.Lease, new JobResult(done.CaseId, done.Revision), clock.GetUtcNow(), CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: completed, but its lease had passed to another worker; the job state was left to that worker");
        JobTelemetry.Ended("SUCCEEDED");
    }

    private async Task DeferAsync(ClaimedJob job, JobOutcome.Defer d)
    {
        JobTelemetry.Deferred(d.Code);
        var after = d.Backoff ? ExponentialBackoff(job.AttemptCount) : options.RetryDelay;
        if (!await queue.DeferAsync(job.Lease, d.Code, clock.GetUtcNow() + after, CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: deferral not recorded, its lease had passed to another worker");
    }

    private TimeSpan ExponentialBackoff(int attemptCount) => options.RetryDelay * Math.Pow(2, Math.Max(0, attemptCount - 1));

    private async Task FailAsync(ClaimedJob job, string errorCode, bool deadLetter)
    {
        JobTelemetry.Failed(errorCode, deadLetter);
        var now = clock.GetUtcNow();
        var failure = new JobFailure(errorCode, deadLetter, now + ExponentialBackoff(job.AttemptCount));
        if (!await queue.FailAsync(job.Lease, failure, now, CancellationToken.None).ConfigureAwait(false))
            Warn?.Invoke($"Job {job.JobId}: failure {errorCode} not recorded, its lease had passed to another worker");
    }
}
