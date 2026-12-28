using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class CaseRuns(ICaseStore store, CaseService service, TimeProvider clock)
{
    public CaseService Service => service;

    public static implicit operator CaseService(CaseRuns runs) => runs.Service;

    public async Task<CaseRecord> CreateAsync(string subjectRef, TriggerEventId triggerEventId, CaseInput input, CancellationToken ct,
        IReadOnlyDictionary<string, string>? files = null, JobAttempt? attempt = null, CaseId? caseId = null)
    {
        var asked = new NewCase(caseId ?? new(Guid.CreateVersion7().ToString()), subjectRef, triggerEventId);
        var first = FirstJobs.Running(asked.CaseId);
        var opened = await store.CreateAsync(CaseRecord.Opened(asked, clock.GetUtcNow()), first, ct);
        var write = attempt is null ? AtOnce : RevisionWrite.Of(attempt);
        return await service.AnalyzeAsync(opened, Gathered(input, files), write with { Ends = new(first.JobId, SearchAttempts.Owner) }, ct);
    }

    public async Task<CaseRecord?> ReanalyzeAsync(CaseId caseId, CaseInput input, CancellationToken ct, IReadOnlyDictionary<string, string>? files = null) =>
        await store.GetAsync(caseId, ct) is { } basis ? await service.AnalyzeAsync(basis, Gathered(input, files), AtOnce, ct) : null;

    private static readonly RevisionWrite AtOnce = new(null, IfStageAnswerMissing: true) { IfNewsNotRead = UnreadNews.Pending };

    private static GatheredInput Gathered(CaseInput input, IReadOnlyDictionary<string, string>? files) => new(input, files ?? new Dictionary<string, string>());
}

internal static class FirstJobs
{
    public const string Triggers = """
        CREATE TRIGGER test_running AFTER INSERT ON job WHEN NEW.idempotency_key LIKE 'running:%'
        BEGIN UPDATE job SET status = 'RUNNING', attempt_count = 1, lease_owner = 'test-worker', lease_expiry = '9999' WHERE job_id = NEW.job_id; END;
        CREATE TRIGGER test_none AFTER INSERT ON job WHEN NEW.idempotency_key LIKE 'none:%'
        BEGIN DELETE FROM job WHERE job_id = NEW.job_id; END;
        """;

    public static NewJob Running(CaseId caseId) => Job(caseId, "running");

    private static NewJob Job(CaseId caseId, string kind)
    {
        var id = Guid.CreateVersion7().ToString();
        return new(new(id), JobTypes.AnalyzeCase, new($"{kind}:{id}"), "{}", caseId);
    }

    public static Task<CaseRecord> CreateAsync(this ICaseStore store, CaseRecord record, CancellationToken ct) => store.CreateAsync(record, Job(record.CaseId, "none"), ct);

    public static async Task<int?> RunAsync(this CaseDocumentsService service, CaseWorkflowJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        var attempt = new JobAttempt(new("j-1"), JsonSerializer.Serialize(job, AmlJson.Options), lastAttempt, default, beforeWrite, "test-worker");
        return Assert.IsType<JobOutcome.Done>(await service.RunAsync(attempt, ct)).Revision;
    }
}
