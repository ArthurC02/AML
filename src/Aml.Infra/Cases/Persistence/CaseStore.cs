using System.Globalization;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Stages;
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

    private sealed record QualityRow(long Hits, long ComparisonCells, long MissingCells, long UncertainCells, long ConflictCells, long NotEvaluated, string FindingsJson);

    public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) =>
        db.WriteAsync(async (c, tx) =>
        {
            try
            {
                await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.Insert"],
                    new { caseId = record.CaseId.ToString(), subjectRef = record.SubjectRef, triggerEventId = record.TriggerEventId.ToString(), caseStatus = Code(record.Status), now = FormatTime(record.CreatedAt) },
                    tx, cancellationToken: ct)).ConfigureAwait(false);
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

    public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
        db.WriteAsync((c, tx) => AcceptAnalysisAsync(c, tx, analysis, status, files, ct), ct);

    private async Task<bool> AcceptAnalysisAsync(SqliteConnection c, SqliteTransaction tx, AnalysisRecord analysis, CaseStatus status,
        IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        var now = FormatTime(analysis.CreatedAt);
        try
        {
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertAnalysis"], new
            {
                caseId = analysis.CaseId.ToString(),
                revision = analysis.Revision,
                caseResult = Code(analysis.CaseResult),
                resultJson = JsonSerializer.Serialize(analysis.Result, AmlJson.Options),
                explanationJson = analysis.Explanation is null ? null : JsonSerializer.Serialize(analysis.Explanation, AmlJson.Options),
                now,
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
        }
        catch (SqliteException e) when (e.SqliteExtendedErrorCode is SqliteDatabase.SqlitePrimaryKeyViolation or SqliteDatabase.SqliteUniqueViolation)
        {
            return false;
        }

        await InsertFactsAsync(c, tx, analysis, ct).ConfigureAwait(false);

        if (files is not null)
            await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.InsertInput"],
                new { caseId = analysis.CaseId.ToString(), revision = analysis.Revision, filesJson = JsonSerializer.Serialize(files), now }, tx, cancellationToken: ct)).ConfigureAwait(false);

        var effectiveOnlyIfCompleted = CaseLifecycle.EffectiveRevision(analysis.CaseResult, analysis.Revision, current: null);
        var moved = await c.ExecuteAsync(new CommandDefinition(db.Sql["Case.AcceptAnalysis"], new
        {
            caseId = analysis.CaseId.ToString(),
            revision = analysis.Revision,
            effectiveRevision = effectiveOnlyIfCompleted,
            caseStatus = Code(status),
            now,
        }, tx, cancellationToken: ct)).ConfigureAwait(false);

        return moved == 1;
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
            lineage is null ? null : new AnalysisLineage(Read<List<InputFile>>(lineage.InputFilesJson), Read<List<ProfileUse>>(lineage.ProfilesJson),
                lineage.SourcePolicyVersion, lineage.CodeCatalogVersion, (int)lineage.SchemaVersion, lineage.AppVersion,
                DateOnly.ParseExact(lineage.AsOf, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Read<List<NameFrequencyUse>>(lineage.NameFrequencyJson), lineage.MatchWeightParameters, lineage.ScorePolicyVersion, lineage.NewsModelVersion,
                lineage.DocumentsJson is null ? null : Read<List<DocumentUse>>(lineage.DocumentsJson)),
            quality is null ? null : ToQuality(quality),
            ParseTime(row.CreatedAt));
    }

    private static AnalysisQuality ToQuality(QualityRow quality) =>
        AnalysisQuality.FromCounts((int)quality.Hits, (int)quality.ComparisonCells, (int)quality.MissingCells, (int)quality.UncertainCells, (int)quality.ConflictCells,
            (int)quality.NotEvaluated, Read<Dictionary<string, int>>(quality.FindingsJson));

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

    private async Task InsertFactsAsync(SqliteConnection c, System.Data.Common.DbTransaction tx, AnalysisRecord a, CancellationToken ct)
    {
        Task Run(string id, object args) => c.ExecuteAsync(new CommandDefinition(db.Sql[id], args, tx, cancellationToken: ct));
        var (caseId, revision) = (a.CaseId.ToString(), a.Revision);
        if (a.Lineage is { } l)
            await Run("Case.InsertLineage", LineageArgs(caseId, revision, l)).ConfigureAwait(false);
        if (a.Quality is { } q)
            await Run("Case.InsertQuality", QualityArgs(caseId, revision, q)).ConfigureAwait(false);

        var hits = a.Result.Hits.Select((h, i) => (Number: i + 1, Hit: h)).ToList();
        await Run("Case.InsertHit", hits.Select(x => HitArgs(caseId, revision, x.Number, x.Hit)).ToList()).ConfigureAwait(false);
        await Run("Case.InsertEvidence", hits.SelectMany(x => x.Hit.Identity.Evidence.Values.Select(e => EvidenceArgs(caseId, revision, x.Number, e))).ToList()).ConfigureAwait(false);
        await Run("Case.InsertReason", hits.SelectMany(x => ReasonArgs(caseId, revision, x.Number, x.Hit)).ToList()).ConfigureAwait(false);
    }

    private static object LineageArgs(string caseId, int revision, AnalysisLineage l) => new
    {
        caseId,
        revision,
        schemaVersion = l.SchemaVersion,
        sourcePolicyVersion = l.SourcePolicyVersion,
        codeCatalogVersion = l.CodeCatalogVersion,
        appVersion = l.AppVersion,
        asOf = l.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        inputFilesJson = JsonSerializer.Serialize(l.InputFiles, AmlJson.Options),
        profilesJson = JsonSerializer.Serialize(l.Profiles, AmlJson.Options),
        newsModelVersion = l.NewsModelVersion,
        documentsJson = l.Documents is null ? null : JsonSerializer.Serialize(l.Documents, AmlJson.Options),
        nameFrequencyJson = JsonSerializer.Serialize(l.NameFrequency, AmlJson.Options),
        matchWeightParameters = l.MatchWeightParameters,
        scorePolicyVersion = l.ScorePolicyVersion,
    };

    private static object QualityArgs(string caseId, int revision, AnalysisQuality q) => new
    {
        caseId,
        revision,
        hits = q.Hits,
        comparisonCells = q.ComparisonCells,
        missingCells = q.MissingCells,
        uncertainCells = q.UncertainCells,
        conflictCells = q.ConflictCells,
        notEvaluated = q.NotEvaluatedProfiles,
        findingsJson = JsonSerializer.Serialize(q.FindingCounts, AmlJson.Options),
    };

    private static object HitArgs(string caseId, int revision, int hitNumber, HitResult hit) => new
    {
        caseId,
        revision,
        hitNumber,
        profileId = hit.Profile.ProfileKey.Id.Value,
        conditionTypes = string.Join(",", hit.Conditions.Select(k => Code(k.Type))),
        legalStage = Code(hit.Conditions.Select(k => k.LegalStage).FirstOrDefault(s => s != LegalStage.Unknown)),
        identityDecision = Code(hit.Identity.Decision),
        stage3Row = hit.Identity.Stage3Row,
        hardConflict = hit.Identity.HardConflict,
        pairResult = Code(hit.PairResult),
        reviewPriority = hit.ReviewPriority is { } p ? Code(p) : null,
    };

    private static object EvidenceArgs(string caseId, int revision, int hitNumber, Core.SharedKernel.Evidence e) => new
    {
        caseId,
        revision,
        hitNumber,
        evidenceGroup = Code(e.Group),
        direction = Code(e.Direction),
        comparisonStatus = Code(e.Status),
        strength = Code(e.Strength),
        detailCode = e.Detail is null ? null : CodeCatalog.Key(e.Detail),
    };

    private static IEnumerable<object> ReasonArgs(string caseId, int revision, int hitNumber, HitResult hit) =>
        new (string Kind, IReadOnlyList<string> Codes)[] { ("IDENTITY", hit.Identity.ReasonCodes), ("PAIR", hit.PairReasonCodes), ("DISPOSITION", hit.Disposition.ReasonCodes) }
            .SelectMany(k => k.Codes.Select((code, seq) => (object)new { caseId, revision, hitNumber, reasonKind = k.Kind, seq, reasonCode = code }));

    public async Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
        var json = await c.QuerySingleOrDefaultAsync<string>(new CommandDefinition(db.Sql["Case.LatestInput"], new { caseId = caseId.ToString() }, cancellationToken: ct)).ConfigureAwait(false);
        return json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    private static CaseRecord Map(CaseRow r) => new(new CaseId(r.CaseId), r.SubjectRef, new TriggerEventId(r.TriggerEventId), ParseCode<CaseStatus>(r.CaseStatus),
        (int)r.CurrentRevision, (int?)r.EffectiveRevision, ParseTime(r.CreatedAt), ParseTime(r.UpdatedAt));
}
