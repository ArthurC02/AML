using System.Globalization;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Stages;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Infra.Cases.Persistence;

internal sealed class AnalysisRows(AnalysisRecord analysis)
{
    private readonly string caseId = analysis.CaseId.ToString();
    private readonly int revision = analysis.Revision;
    private readonly List<(int Number, HitResult Hit)> hits = [.. analysis.Result.Hits.Select((h, i) => (i + 1, h))];

    public object Lineage(AnalysisLineage l) => new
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

    public object Quality(AnalysisQuality q) => new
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

    public List<object> Hits() => [.. hits.Select(x => Hit(x.Number, x.Hit))];

    public List<object> Evidence() => [.. hits.SelectMany(x => x.Hit.Identity.Evidence.Values.Select(e => Evidence(x.Number, e)))];

    public List<object> Reasons() => [.. hits.SelectMany(x => Reasons(x.Number, x.Hit))];

    private object Hit(int hitNumber, HitResult hit) => new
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

    private object Evidence(int hitNumber, Core.SharedKernel.Evidence e) => new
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

    private IEnumerable<object> Reasons(int hitNumber, HitResult hit) =>
        new (string Kind, IReadOnlyList<string> Codes)[] { ("IDENTITY", hit.Identity.ReasonCodes), ("PAIR", hit.PairReasonCodes), ("DISPOSITION", hit.Disposition.ReasonCodes) }
            .SelectMany(k => k.Codes.Select((code, seq) => (object)new { caseId, revision, hitNumber, reasonKind = k.Kind, seq, reasonCode = code }));
}
