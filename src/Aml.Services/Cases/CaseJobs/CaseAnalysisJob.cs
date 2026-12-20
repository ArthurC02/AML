using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases.CaseJobs;

public sealed record BatchItemRequest(string SubjectRef, string TriggerEventId, IReadOnlyDictionary<string, string> Files, IReadOnlyList<string>? PageIds = null,
    bool SearchList = false, IReadOnlyList<string?>? PageUrls = null);

/// <summary>The ANALYZE_CASE job: one Case's first analysis, run by the job worker.</summary>
public sealed class CaseAnalysisJob(CaseService cases, ICaseInputFiles caseFiles, CasePagesService? casePages = null) : IJobHandler
{
    public const string InvalidInput = "INVALID_INPUT";

    public string JobType => JobTypes.AnalyzeCase;

    /// <summary>The trigger's length goes first, so a ':' inside a ref cannot give two (trigger, subject) items one key.</summary>
    public static IdempotencyKey IdempotencyKey(BatchItemRequest item) => new($"{JobTypes.AnalyzeCase}:{item.TriggerEventId.Length}:{item.TriggerEventId}:{item.SubjectRef}");

    /// <summary>One job per item, all under <paramref name="batchId"/>.</summary>
    public static IReadOnlyList<NewJob> Jobs(BatchId batchId, IEnumerable<BatchItemRequest> items) =>
        [.. items.Select(item => new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.AnalyzeCase, batchId, IdempotencyKey(item), JsonSerializer.Serialize(item, AmlJson.Options)))];

    /// <summary>Unusable files are refused: retrying them cannot help. What else the reader throws is its own fault, not the files'.</summary>
    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<BatchItemRequest>(attempt.Payload) is not { SubjectRef: not null, TriggerEventId: not null, Files: not null } item)
            return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        if (Read(item.Files) is not { } input) return new JobOutcome.DeadLetter(InvalidInput);
        var record = await cases.CreateAsync(item.SubjectRef, new TriggerEventId(item.TriggerEventId), input, ct, item.Files,
            new RevisionWrite(attempt.BeforeWrite, IfStageAnswerMissing: attempt.LastAttempt), new CaseId(attempt.JobId.Value)).ConfigureAwait(false);
        // Queued once: a re-run of this job after a lost write queues none.
        if (casePages is not null) await casePages.QueueAsync(record.CaseId, item.Files, ct).ConfigureAwait(false);
        return new JobOutcome.Done(record.CaseId, record.CurrentRevision);
    }

    private CaseInput? Read(IReadOnlyDictionary<string, string> files)
    {
        try
        {
            return caseFiles.Read(files);
        }
        catch (CaseInputException)
        {
            return null;
        }
    }

    public JobOutcome? Outcome(Exception e) => e is StageAnswerMissingException ? new JobOutcome.Retry(StageAnswerMissingException.Code) : null;
}

public static class CaseBatches
{
    /// <summary>The items queued as one batch of ANALYZE_CASE jobs.</summary>
    public static Task<BatchSubmitted> SubmitAsync(this BatchService batch, IReadOnlyList<BatchItemRequest> items, CancellationToken ct) =>
        batch.SubmitAsync(batchId => CaseAnalysisJob.Jobs(batchId, items), ct);
}
