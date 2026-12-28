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
    private readonly List<(int Number, AlertResult Alert)> alerts = [.. analysis.Result.Alerts.Select((h, i) => (i + 1, h))];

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
        alerts = q.Alerts,
        comparisonCells = q.ComparisonCells,
        missingCells = q.MissingCells,
        uncertainCells = q.UncertainCells,
        conflictCells = q.ConflictCells,
        notEvaluated = q.NotEvaluatedProfiles,
        findingsJson = JsonSerializer.Serialize(q.FindingCounts, AmlJson.Options),
    };

    public List<object> Alerts() => [.. alerts.Select(x => Alert(x.Number, x.Alert))];

    public List<object> Evidence() => [.. alerts.SelectMany(x => x.Alert.Identity.Evidence.Values.Select(e => Evidence(x.Number, e)))];

    public List<object> Reasons() => [.. alerts.SelectMany(x => Reasons(x.Number, x.Alert))];

    private object Alert(int alertNumber, AlertResult alert) => new
    {
        caseId,
        revision,
        alertNumber,
        profileId = alert.Profile.ProfileKey.Id.Value,
        conditionTypes = string.Join(",", alert.Conditions.Select(k => Code(k.Type))),
        legalStage = Code(alert.Conditions.Select(k => k.LegalStage).FirstOrDefault(s => s != LegalStage.Unknown)),
        identityDecision = Code(alert.Identity.Decision),
        stage3Row = alert.Identity.Stage3Row,
        hardConflict = alert.Identity.HardConflict,
        pairResult = Code(alert.PairResult),
        reviewPriority = alert.ReviewPriority is { } p ? Code(p) : null,
    };

    private object Evidence(int alertNumber, Core.SharedKernel.Evidence e) => new
    {
        caseId,
        revision,
        alertNumber,
        evidenceGroup = Code(e.Group),
        direction = Code(e.Direction),
        comparisonStatus = Code(e.Status),
        strength = Code(e.Strength),
        detailCode = e.Detail is null ? null : CodeCatalog.Key(e.Detail),
    };

    private IEnumerable<object> Reasons(int alertNumber, AlertResult alert) =>
        new (string Kind, IReadOnlyList<string> Codes)[] { ("IDENTITY", alert.Identity.ReasonCodes), ("PAIR", alert.PairReasonCodes), ("DISPOSITION", alert.Disposition.ReasonCodes) }
            .SelectMany(k => k.Codes.Select((code, seq) => (object)new { caseId, revision, alertNumber, reasonKind = k.Kind, seq, reasonCode = code }));
}
