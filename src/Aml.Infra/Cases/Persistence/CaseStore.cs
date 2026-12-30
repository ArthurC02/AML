using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Core.SharedKernel.EnumCodes;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Cases.Persistence;

public sealed class CaseStore(SqliteDatabase db) : ICaseStore, IJobOwner
{
    private readonly JobQueue _queue = new(db);

    private sealed record CaseRow(string CaseId, string SubjectRef, string TriggerEventId, string CaseStatus,
        long CurrentRevision, long? EffectiveRevision, string CreatedAt, string UpdatedAt);

    private sealed record AnalysisRow(string ResultJson, string ExplanationJson, string LineageJson, string CreatedAt);

    private sealed class RevisionRow
    {
        public long Revision { get; set; }
        public string CreatedAt { get; set; } = "";
        public string CaseResult { get; set; } = "";
        public bool Effective { get; set; }
        public long? Changes { get; set; }
    }

    private sealed record QualityRow(long Alerts, long ComparisonCells, long MissingCells, long UncertainCells, long ConflictCells, long NotEvaluated, string FindingsJson);

    private sealed class WorkRow
    {
        public bool HasOpenWork { get; set; }
        public string? ErrorCode { get; set; }
        public string? CompletedAt { get; set; }
        public bool OfAnalysis { get; set; }
    }

    private sealed record FinishRow(long FinishNumber, string CaseId, string TriggerEventId, string? CaseResult, long? Revision, string? Problem, string FinishedAt);

    public Task<CaseRecord> CreateAsync(CaseRecord record, NewJob analysis, CancellationToken ct) =>
        db.WriteAsync(async tx =>
        {
            if (!await tx.InsertsAsync(db.Sql["Case.Insert"], Args(record), ct).ConfigureAwait(false))
                return await ExistingCaseOfSameTriggerAndSubjectAsync(tx, record, ct).ConfigureAwait(false);
            await _queue.TryEnqueueAsync(tx, analysis, FormatTime(record.CreatedAt), ct).ConfigureAwait(false);
            return record;
        }, ct);

    private async Task<CaseRecord> ExistingCaseOfSameTriggerAndSubjectAsync(SqliteTransaction tx, CaseRecord record, CancellationToken ct) =>
        await tx.AllAsync<CaseRow>(db.Sql["Case.GetByTrigger"], new { triggerEventId = record.TriggerEventId.ToString(), subjectRef = record.SubjectRef }, ct).ConfigureAwait(false) is [var row]
            ? Map(row) : throw new InvalidOperationException($"Case {record.CaseId} is stored for another trigger event or subject.");

    public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) =>
        await db.OneAsync<CaseRow>("Case.GetById", new { caseId = caseId.ToString() }, ct).ConfigureAwait(false) is { } row ? Map(row) : null;

    public async Task<CaseStanding?> GetStandingAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var standing = await c.QueryAsync<CaseRow, WorkRow, CaseStanding>(new CommandDefinition(db.Sql["Case.Standing"], new { caseId = caseId.ToString() }, cancellationToken: ct),
            (row, work) => new(Map(row), work.HasOpenWork, work.ErrorCode is null ? null : new(work.ErrorCode, ParseTime(work.CompletedAt!), work.OfAnalysis)),
            splitOn: "has_open_work").ConfigureAwait(false);
        return standing.SingleOrDefault();
    }

    public async Task<IReadOnlyList<(long Number, CaseChange Change)>> FinishesAsync(long after, int limit, CancellationToken ct)
    {
        var rows = await db.AllAsync<FinishRow>("Case.Finishes", new { after, limit }, ct).ConfigureAwait(false);
        return [.. rows.Select(row => (row.FinishNumber, new CaseChange(new CaseId(row.CaseId), new TriggerEventId(row.TriggerEventId),
            row.CaseResult is null ? null : ParseCode<ScreeningAssessment>(row.CaseResult), (int?)row.Revision, ParseTime(row.FinishedAt), row.Problem)))];
    }

    Task IJobOwner.CaseJobEndedAsync(SqliteTransaction tx, string caseId, CancellationToken ct) => FinishAsync(tx, caseId, ct);

    private Task<int> FinishAsync(SqliteTransaction tx, string caseId, CancellationToken ct) =>
        tx.ExecuteAsync(db.Sql["Case.Finish"], new { caseId }, ct);

    public async Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, RevisionInput input, CancellationToken ct)
    {
        using var durable = input.Ends is null ? null : WriteDurability.Durable();
        return await db.WriteAsync(async tx =>
        {
            if (!await tx.InsertsAsync(db.Sql["Case.InsertAnalysis"], AnalysisArgs(analysis), ct).ConfigureAwait(false)) return false;
            await tx.ExecuteAsync(db.Sql["Case.InsertQuality"], QualityArgs(analysis), ct).ConfigureAwait(false);
            await tx.ExecuteAsync(db.Sql["Case.InsertInput"],
                new { caseId = analysis.CaseId.ToString(), revision = analysis.Revision, filesJson = JsonSerializer.Serialize(input.Files), now = FormatTime(analysis.CreatedAt) }, ct).ConfigureAwait(false);
            if (await tx.ExecuteAsync(db.Sql["Case.AcceptAnalysis"], Args(accepted), ct).ConfigureAwait(false) != 1)
                throw new InvalidOperationException($"Case {accepted.CaseId} is not at the revision before {accepted.CurrentRevision}; nothing was written.");
            await PassOnAsync(tx, analysis, input, ct).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    private async Task PassOnAsync(SqliteTransaction tx, AnalysisRecord written, RevisionInput input, CancellationToken ct)
    {
        if (input.Next is { } job) await _queue.TryEnqueueAsync(tx, job, FormatTime(written.CreatedAt), ct).ConfigureAwait(false);
        if (input.Ends is not { } lease) return;
        await _queue.CompleteAsync(tx, lease, (written.Revision, written.CreatedAt), ct).ConfigureAwait(false);
        await FinishAsync(tx, written.CaseId.ToString(), ct).ConfigureAwait(false);
    }

    private static object Args(CaseRecord caseRecord) => new
    {
        caseId = caseRecord.CaseId.ToString(),
        subjectRef = caseRecord.SubjectRef,
        triggerEventId = caseRecord.TriggerEventId.ToString(),
        caseStatus = Code(caseRecord.Status),
        currentRevision = caseRecord.CurrentRevision,
        effectiveRevision = caseRecord.EffectiveRevision,
        createdAt = FormatTime(caseRecord.CreatedAt),
        updatedAt = FormatTime(caseRecord.UpdatedAt),
    };

    private static object AnalysisArgs(AnalysisRecord analysis) => new
    {
        caseId = analysis.CaseId.ToString(),
        revision = analysis.Revision,
        caseResult = Code(analysis.CaseResult),
        resultJson = JsonSerializer.Serialize(analysis.Result, AmlJson.Options),
        explanationJson = JsonSerializer.Serialize(analysis.Explanation, AmlJson.Options),
        lineageJson = JsonSerializer.Serialize(analysis.Lineage, AmlJson.Options),
        now = FormatTime(analysis.CreatedAt),
    };

    public async Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var args = new { caseId = caseId.ToString(), revision };
        var row = await c.QuerySingleOrDefaultAsync<AnalysisRow>(new CommandDefinition(db.Sql["Case.GetAnalysis"], args, cancellationToken: ct)).ConfigureAwait(false);
        if (row is null) return null;
        var quality = await c.QuerySingleAsync<QualityRow>(new CommandDefinition(db.Sql["Case.GetQuality"], args, cancellationToken: ct)).ConfigureAwait(false);
        return new AnalysisRecord(caseId, revision, Read<CaseAnalysis>(row.ResultJson), Read<CaseExplanation>(row.ExplanationJson), Read<AnalysisLineage>(row.LineageJson),
            ToQuality(quality), ParseTime(row.CreatedAt));
    }

    private static AnalysisQuality ToQuality(QualityRow quality) =>
        new((int)quality.Alerts, (int)quality.ComparisonCells, (int)quality.MissingCells, (int)quality.UncertainCells, (int)quality.ConflictCells,
            (int)quality.NotEvaluated, Read<Dictionary<string, int>>(quality.FindingsJson));

    public async Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, NumberedPage page, CancellationToken ct)
    {
        var rows = await db.AllAsync<RevisionRow>("Case.Revisions", new { caseId = caseId.ToString(), after = page.After, limit = page.Size }, ct).ConfigureAwait(false);
        return rows.ConvertAll(r => new RevisionLine((int)r.Revision, ParseTime(r.CreatedAt), ParseCode<ScreeningAssessment>(r.CaseResult), r.Effective, (int?)r.Changes));
    }

    public async Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct)
    {
        var (limit, after) = page;
        var rows = await db.AllAsync<CaseRow>("Case.Search",
            new { subjectRef = query.SubjectRef, triggerEventId = query.TriggerEventId?.ToString(), afterAt = after is { } a ? FormatTime(a.At) : null, afterId = after?.Id, limit }, ct).ConfigureAwait(false);
        return rows.ConvertAll(Map);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, AmlJson.Options)
        ?? throw new InvalidOperationException($"Stored {typeof(T).Name} is empty");

    private static object QualityArgs(AnalysisRecord analysis) => new
    {
        caseId = analysis.CaseId.ToString(),
        revision = analysis.Revision,
        alerts = analysis.Quality.Alerts,
        comparisonCells = analysis.Quality.ComparisonCells,
        missingCells = analysis.Quality.MissingCells,
        uncertainCells = analysis.Quality.UncertainCells,
        conflictCells = analysis.Quality.ConflictCells,
        notEvaluated = analysis.Quality.NotEvaluatedProfiles,
        findingsJson = JsonSerializer.Serialize(analysis.Quality.FindingCounts, AmlJson.Options),
    };

    public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) =>
        await db.OneAsync<string>("Case.LatestInput", new { caseId = caseId.ToString() }, ct).ConfigureAwait(false) is { } json
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) : null;

    private static CaseRecord Map(CaseRow row) => new(new CaseId(row.CaseId), row.SubjectRef, new TriggerEventId(row.TriggerEventId), ParseCode<CaseStatus>(row.CaseStatus),
        (int)row.CurrentRevision, (int?)row.EffectiveRevision, ParseTime(row.CreatedAt), ParseTime(row.UpdatedAt));
}
