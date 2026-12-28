using System.Globalization;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Persistence;
using Aml.Services.Ports;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Core.SharedKernel.EnumCodes;
using static Aml.Infra.Persistence.SqliteValues;

namespace Aml.Infra.Cases.Persistence;

public sealed class CaseStore(SqliteDatabase db) : ICaseStore
{
    private sealed record CaseRow(string CaseId, string SubjectRef, string TriggerEventId, string CaseStatus,
        long CurrentRevision, long? EffectiveRevision, string CreatedAt, string UpdatedAt);

    private sealed record AnalysisRow(string CaseId, long Revision, string CaseResult, string ResultJson, string? ExplanationJson, string CreatedAt);

    private sealed record LineageRow(string InputFilesJson, string ProfilesJson, string SourcePolicyVersion, string CodeCatalogVersion, long SchemaVersion, string AppVersion, string AsOf,
        string? NewsModelVersion, string? DocumentsJson, string NameFrequencyJson, string MatchWeightParameters, string ScorePolicyVersion);

    private sealed class RevisionRow
    {
        public long Revision { get; set; }
        public string CreatedAt { get; set; } = "";
        public string CaseResult { get; set; } = "";
        public bool Effective { get; set; }
        public long? Changes { get; set; }
    }

    private sealed record QualityRow(long Alerts, long ComparisonCells, long MissingCells, long UncertainCells, long ConflictCells, long NotEvaluated, string FindingsJson);

    public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            try
            {
                await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.Insert"], Args(record), tx, cancellationToken: ct)).ConfigureAwait(false);
                return record;
            }
            catch (SqliteException e) when (e.SqliteExtendedErrorCode is SqliteDatabase.SqliteUniqueViolation or SqliteDatabase.SqlitePrimaryKeyViolation)
            {
                return await ExistingCaseOfSameTriggerAndSubjectAsync(c, tx, record, ct).ConfigureAwait(false);
            }
        }, ct);

    private async Task<CaseRecord> ExistingCaseOfSameTriggerAndSubjectAsync(SqliteConnection c, SqliteTransaction tx, CaseRecord record, CancellationToken ct)
    {
        var row = await c.QuerySingleAsync<CaseRow>(new CommandDefinition(db.Sql["Case.GetByTrigger"],
            new { triggerEventId = record.TriggerEventId.ToString(), subjectRef = record.SubjectRef }, tx, cancellationToken: ct)).ConfigureAwait(false);
        return Map(row);
    }

    public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var row = await c.QuerySingleOrDefaultAsync<CaseRow>(new CommandDefinition(db.Sql["Case.GetById"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return row is null ? null : Map(row);
    }

    public Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            if (!await InsertedAsync(tx, analysis, ct).ConfigureAwait(false)) return false;
            await InsertFactsAsync(tx, analysis, ct).ConfigureAwait(false);
            if (files is not null)
                await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertInput"],
                    new { caseId = analysis.CaseId.ToString(), revision = analysis.Revision, filesJson = JsonSerializer.Serialize(files), now = FormatTime(analysis.CreatedAt) }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.AcceptAnalysis"], Args(accepted), tx, cancellationToken: ct)).ConfigureAwait(false) == 1
                ? true : throw new InvalidOperationException($"Case {accepted.CaseId} is not at the revision before {accepted.CurrentRevision}; nothing was written.");
        }, ct);

    private static object Args(CaseRecord c) => new
    {
        caseId = c.CaseId.ToString(),
        subjectRef = c.SubjectRef,
        triggerEventId = c.TriggerEventId.ToString(),
        caseStatus = Code(c.Status),
        currentRevision = c.CurrentRevision,
        effectiveRevision = c.EffectiveRevision,
        createdAt = FormatTime(c.CreatedAt),
        updatedAt = FormatTime(c.UpdatedAt),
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
                explanationJson = analysis.Explanation is null ? null : JsonSerializer.Serialize(analysis.Explanation, AmlJson.Options),
                now = FormatTime(analysis.CreatedAt),
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is SqliteDatabase.SqlitePrimaryKeyViolation or SqliteDatabase.SqliteUniqueViolation)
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
        var lineage = await c.QuerySingleOrDefaultAsync<LineageRow>(new CommandDefinition(db.Sql["Case.GetLineage"], args, cancellationToken: ct)).ConfigureAwait(false);
        var quality = await c.QuerySingleOrDefaultAsync<QualityRow>(new CommandDefinition(db.Sql["Case.GetQuality"], args, cancellationToken: ct)).ConfigureAwait(false);
        return new AnalysisRecord(new CaseId(row.CaseId), (int)row.Revision, ParseCode<ScreeningAssessment>(row.CaseResult),
            Read<CaseAnalysis>(row.ResultJson), row.ExplanationJson is null ? null : Read<CaseExplanation>(row.ExplanationJson),
            lineage is null ? null : ToLineage(lineage),
            quality is null ? null : ToQuality(quality),
            ParseTime(row.CreatedAt));
    }

    private static AnalysisLineage ToLineage(LineageRow lineage) =>
        new(Read<List<InputFile>>(lineage.InputFilesJson), Read<List<ProfileUse>>(lineage.ProfilesJson),
            lineage.SourcePolicyVersion, lineage.CodeCatalogVersion, (int)lineage.SchemaVersion, lineage.AppVersion,
            DateOnly.ParseExact(lineage.AsOf, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Read<List<NameFrequencyUse>>(lineage.NameFrequencyJson), lineage.MatchWeightParameters, lineage.ScorePolicyVersion, lineage.NewsModelVersion,
            lineage.DocumentsJson is null ? null : Read<List<DocumentUse>>(lineage.DocumentsJson));

    private static AnalysisQuality ToQuality(QualityRow quality) =>
        new AnalysisQuality((int)quality.Alerts, (int)quality.ComparisonCells, (int)quality.MissingCells, (int)quality.UncertainCells, (int)quality.ConflictCells,
            null, null, null, (int)quality.NotEvaluated, Read<Dictionary<string, int>>(quality.FindingsJson)).WithRates();

    public async Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<RevisionRow>(new CommandDefinition(db.Sql["Case.Revisions"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(r => new RevisionLine((int)r.Revision, ParseTime(r.CreatedAt), ParseCode<ScreeningAssessment>(r.CaseResult), r.Effective, (int?)r.Changes)).ToList();
    }

    public async Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var rows = await c.QueryAsync<CaseRow>(new CommandDefinition(db.Sql["Case.Search"],
            new { subjectRef = query.SubjectRef, triggerEventId = query.TriggerEventId?.ToString(), afterAt = after is { } a ? FormatTime(a.At) : null, afterId = after?.Id, limit }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, AmlJson.Options)
        ?? throw new InvalidOperationException($"Stored {typeof(T).Name} is empty");

    private async Task InsertFactsAsync(SqliteTransaction tx, AnalysisRecord analysis, CancellationToken ct)
    {
        Task Run(string id, object args) => tx.Connection!.ExecuteAsync(new CommandDefinition(db.Sql[id], args, tx, cancellationToken: ct));
        var rows = new AnalysisRows(analysis);
        if (analysis.Lineage is { } lineage) await Run("Case.InsertLineage", rows.Lineage(lineage)).ConfigureAwait(false);
        if (analysis.Quality is { } quality) await Run("Case.InsertQuality", rows.Quality(quality)).ConfigureAwait(false);
        await Run("Case.InsertAlert", rows.Alerts()).ConfigureAwait(false);
        await Run("Case.InsertEvidence", rows.Evidence()).ConfigureAwait(false);
        await Run("Case.InsertReason", rows.Reasons()).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var json = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition(db.Sql["Case.LatestInput"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    private static CaseRecord Map(CaseRow r) => new(new CaseId(r.CaseId), r.SubjectRef, new TriggerEventId(r.TriggerEventId), ParseCode<CaseStatus>(r.CaseStatus),
        (int)r.CurrentRevision, (int?)r.EffectiveRevision, ParseTime(r.CreatedAt), ParseTime(r.UpdatedAt));
}
