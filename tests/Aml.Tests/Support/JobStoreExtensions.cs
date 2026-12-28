using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests;

public sealed record JobItem(JobId JobId, string JobType, JobStatus Status, int AttemptCount, CaseId? CaseId, int? AnalysisRevision, string? ErrorCode, DateTimeOffset? CompletedAt);

internal static class JobStoreExtensions
{
    private sealed record Row(string JobId, string JobType, string Status, long AttemptCount, string? CaseId, long? AnalysisRevision, string? ErrorCode, string? CompletedAt);

    public static JobStore Jobs(SqliteDatabase db) => new(db, [new DocumentStore(db), new SearchStore(db), new JudgmentLookupStore(db), new CaseStore(db)]);

    public static Task<bool> EnqueueAsync(this IJobStore jobs, string jobId, string jobType, string idempotencyKey, string payload, DateTimeOffset now, CancellationToken ct) =>
        jobs.EnqueueAsync(new NewJob(new(jobId), jobType, new(idempotencyKey), payload), now, ct);

    public static async Task<IReadOnlyList<JobItem>> JobsAsync(this SqliteDatabase db, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<Row>("SELECT job_id, job_type, status, attempt_count, case_id, analysis_revision, error_code, completed_at FROM job ORDER BY created_at, job_id");
        return [.. rows.Select(r => new JobItem(new(r.JobId), r.JobType, EnumCodes.ParseCode<JobStatus>(r.Status), (int)r.AttemptCount, r.CaseId is null ? null : new(r.CaseId),
            (int?)r.AnalysisRevision, r.ErrorCode, r.CompletedAt is null ? null : SqliteValues.ParseTime(r.CompletedAt)))];
    }

    public static async Task<JobItem> JobAsync(this SqliteDatabase db, JobId jobId, CancellationToken ct) => (await db.JobsAsync(ct)).Single(job => job.JobId == jobId);

    public static async Task<CaseId> QueueCaseAsync(this ICaseStore cases, string subjectRef, string triggerEventId, IReadOnlyDictionary<string, string> files, CancellationToken ct, DateTimeOffset? at = null)
    {
        var asked = CaseRecord.Opened(new(new(Guid.CreateVersion7().ToString()), subjectRef, new(triggerEventId)), at ?? TimeProvider.System.GetUtcNow());
        var upload = new CaseUpload(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)));
        return (await cases.CreateAsync(asked, new CaseAnalysisRequest(asked.CaseId, upload).Job(), ct)).CaseId;
    }

    public static async Task<JobItem> AnalysisJobAsync(this SqliteDatabase db, CaseId caseId, CancellationToken ct) =>
        (await db.JobsAsync(ct)).Last(job => job.CaseId == caseId && job.JobType == Services.Jobs.JobTypes.AnalyzeCase);
}
