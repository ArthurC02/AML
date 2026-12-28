using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;

namespace Aml.Tests;

internal static class CaseServiceCalls
{
    public static async Task<CaseRecord> CreateAsync(this CaseService service, string subjectRef, TriggerEventId triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, JobAttempt? attempt = null, CaseId? caseId = null) =>
        (await service.CreateOrGetAsync(new(caseId ?? NewId(), subjectRef, triggerEventId), Gathered(input, files), attempt, ct)).Case;

    public static Task<(CaseRecord Case, bool Inserted)> CreateOrGetAsync(this CaseService service, string subjectRef, TriggerEventId triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null) =>
        service.CreateOrGetAsync(new(NewId(), subjectRef, triggerEventId), Gathered(input, files), attempt: null, ct);

    public static Task<CaseRecord?> ReanalyzeAsync(this CaseService service, CaseId caseId, CaseInput input, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null) =>
        service.ReanalyzeAsync(caseId, Gathered(input, files), ct);

    public static Task<BatchSubmitted> SubmitAsync(this BatchService batch, IReadOnlyList<BatchItemRequest> items, CancellationToken ct) =>
        batch.SubmitAsync(batchId => CaseAnalysisJob.Jobs(batchId, items), ct);

    public static async Task<int?> RunAsync(this CaseDocumentsService service, CaseDocumentsJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        var attempt = new JobAttempt(new("j-1"), JsonSerializer.Serialize(job, AmlJson.Options), lastAttempt, default, beforeWrite, "test-worker");
        return Assert.IsType<JobOutcome.Done>(await service.RunAsync(attempt, ct)).Revision;
    }

    private static CaseId NewId() => new(Guid.CreateVersion7().ToString());

    private static GatheredInput Gathered(CaseInput input, IReadOnlyDictionary<string, string>? files) => new(input, files ?? new Dictionary<string, string>());
}
