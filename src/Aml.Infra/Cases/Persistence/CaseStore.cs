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
        db.WriteAsync(async (c, tx) =>
        {
            try
            {
                await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.Insert"], Args(record), tx, cancellationToken: ct)).ConfigureAwait(false);
                await _queue.TryEnqueueAsync(tx, analysis, FormatTime(record.CreatedAt), ct).ConfigureAwait(false);
                return record;
            }
            catch (SqliteException e) when (SqliteDatabase.IsDuplicate(e))
            {
                return await ExistingCaseOfSameTriggerAndSubjectAsync(c, tx, record, ct).ConfigureAwait(false);
            }
        }, ct);

    private async Task<CaseRecord> ExistingCaseOfSameTriggerAndSubjectAsync(SqliteConnection c, SqliteTransaction tx, CaseRecord record, CancellationToken ct)
    {
        var row = await c.QuerySingleOrDefaultAsync<CaseRow>(new CommandDefinition(db.Sql["Case.GetByTrigger"],
            new { triggerEventId = record.TriggerEventId.ToString(), subjectRef = record.SubjectRef }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? throw new InvalidOperationException($"Case {record.CaseId} is stored for another trigger event or subject.") : Map(row);
    }

    public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<CaseRow>(new CommandDefinition(db.Sql["Case.GetById"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? null : Map(row);
    }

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
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<FinishRow>(new CommandDefinition(db.Sql["Case.Finishes"], new { after, limit }, cancellationToken: ct)).ConfigureAwait(false);
        return [.. rows.Select(row => (row.FinishNumber, new CaseChange(new CaseId(row.CaseId), new TriggerEventId(row.TriggerEventId),
            row.CaseResult is null ? null : ParseCode<ScreeningAssessment>(row.CaseResult), (int?)row.Revision, ParseTime(row.FinishedAt), row.Problem)))];
    }

    Task IJobOwner.CaseJobEndedAsync(SqliteTransaction tx, string caseId, CancellationToken ct) => FinishAsync(tx, caseId, ct);

    private Task<int> FinishAsync(SqliteTransaction tx, string caseId, CancellationToken ct) =>
        tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Case.Finish"], new { caseId }, tx, cancellationToken: ct));

    public async Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, RevisionInput input, CancellationToken ct)
    {
        using var durable = input.Ends is null ? null : WriteDurability.Durable();
        return await db.WriteAsync(async (c, tx) =>
        {
            if (!await InsertedAsync(tx, analysis, ct).ConfigureAwait(false)) return false;
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertQuality"], QualityArgs(analysis), tx, cancellationToken: ct)).ConfigureAwait(false);
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertInput"],
                new { caseId = analysis.CaseId.ToString(), revision = analysis.Revision, filesJson = JsonSerializer.Serialize(input.Files), now = FormatTime(analysis.CreatedAt) }, tx, cancellationToken: ct)).ConfigureAwait(false);
            if (await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.AcceptAnalysis"], Args(accepted), tx, cancellationToken: ct)).ConfigureAwait(false) != 1)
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

    private async Task<bool> InsertedAsync(SqliteTransaction tx, AnalysisRecord analysis, CancellationToken ct)
    {
        try
        {
            await tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertAnalysis"], new
            {
                caseId = analysis.CaseId.ToString(),
                revision = analysis.Revision,
                caseResult = Code(analysis.CaseResult),
                resultJson = JsonSerializer.Serialize(analysis.Result, AmlJson.Options),
                explanationJson = JsonSerializer.Serialize(analysis.Explanation, AmlJson.Options),
                lineageJson = JsonSerializer.Serialize(analysis.Lineage, AmlJson.Options),
                now = FormatTime(analysis.CreatedAt),
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (SqliteDatabase.IsDuplicate(e))
        {
            return false;
        }
    }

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

    public async Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<RevisionRow>(new CommandDefinition(db.Sql["Case.Revisions"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new RevisionLine((int)r.Revision, ParseTime(r.CreatedAt), ParseCode<ScreeningAssessment>(r.CaseResult), r.Effective, (int?)r.Changes)).ToList();
    }

    public async Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct)
    {
        var (limit, after) = page;
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<CaseRow>(new CommandDefinition(db.Sql["Case.Search"],
            new { subjectRef = query.SubjectRef, triggerEventId = query.TriggerEventId?.ToString(), afterAt = after is { } a ? FormatTime(a.At) : null, afterId = after?.Id, limit }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(Map).ToList();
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

    public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var json = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition(db.Sql["Case.LatestInput"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    private static CaseRecord Map(CaseRow row) => new(new CaseId(row.CaseId), row.SubjectRef, new TriggerEventId(row.TriggerEventId), ParseCode<CaseStatus>(row.CaseStatus),
        (int)row.CurrentRevision, (int?)row.EffectiveRevision, ParseTime(row.CreatedAt), ParseTime(row.UpdatedAt));
}
