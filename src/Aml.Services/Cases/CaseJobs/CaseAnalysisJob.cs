using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases.CaseJobs;

public sealed record BatchItemRequest(string SubjectRef, string TriggerEventId, IReadOnlyDictionary<string, string> Files, IReadOnlyList<string>? DocumentIds = null,
    bool SearchList = false, IReadOnlyList<string?>? PageUrls = null)
{
    public BatchItemRequest With(IReadOnlyDictionary<string, string> added)
    {
        var all = new Dictionary<string, string>(Files);
        foreach (var (name, text) in added) all[name] = text;
        return this with { Files = all };
    }
}

public sealed class CaseAnalysisJob(CaseService cases, ICaseInputFiles caseFiles, CaseDocumentsService caseDocuments) : IJobHandler
{
    public const string InvalidInput = "INVALID_INPUT";

    public string JobType => JobTypes.AnalyzeCase;

    public static IdempotencyKey IdempotencyKey(BatchItemRequest item) => new($"{JobTypes.AnalyzeCase}:{item.TriggerEventId.Length}:{item.TriggerEventId}:{item.SubjectRef}");

    public static IReadOnlyList<NewJob> Jobs(BatchId batchId, IEnumerable<BatchItemRequest> items) =>
        [.. items.Select(item => new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.AnalyzeCase, batchId, IdempotencyKey(item), JsonSerializer.Serialize(item, AmlJson.Options)))];

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<BatchItemRequest>(attempt.Payload) is not { SubjectRef: not null, TriggerEventId: not null, Files: not null } item)
            return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        if (Read(item.Files) is not { } input) return new JobOutcome.DeadLetter(InvalidInput);
        var asked = new NewCase(new CaseId(attempt.JobId.Value), item.SubjectRef, new TriggerEventId(item.TriggerEventId));
        var (record, _) = await cases.CreateOrGetAsync(asked, new(input, item.Files), attempt, ct).ConfigureAwait(false);
        await caseDocuments.QueueAsync(record.CaseId, item.Files, ct).ConfigureAwait(false);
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
