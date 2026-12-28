using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;

namespace Aml.Tests.Synthetic;

public sealed record PairOutcome(SyntheticCase Case, CandidateTruth Truth, AlertResult? Alert, IdentityScore? Score, IReadOnlyList<string> FieldErrors,
    bool ConditionRight, bool? StageRight, string Loss, string DataCarried);

public static class SyntheticMeasure
{
    public static IReadOnlyList<PairOutcome> Run(IReadOnlyList<SyntheticCase> cases, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null)
    {
        var outcomes = new List<PairOutcome>();
        foreach (var c in cases) outcomes.AddRange(Outcomes(c, asOf, stageReaders));
        return outcomes;
    }

    private static IEnumerable<PairOutcome> Outcomes(SyntheticCase c, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders)
    {
        CaseInput input;
        try
        {
            input = TxtCaseReader.ReadFiles(c.Files);
        }
        catch (CaseInputException e)
        {
            return c.Candidates.Select(t => new PairOutcome(c, t, null, null, [$"ingest:{e.File}:{e.Problem}"], false, null, "extraction: Case not ingested", "-"));
        }
        var analysis = CaseAnalyzer.Analyze(input, asOf: asOf, stageReaders: stageReaders);
        var subjectErrors = SubjectErrors(c.Subject, input);
        return c.Candidates.Select(t => Outcome(new(c, t), analysis.Alerts.FirstOrDefault(h => h.Profile.ProfileKey.ToString() == t.ProfileKey), [.. subjectErrors, .. ProfileErrors(t, input)]));
    }

    private static PairOutcome Outcome((SyntheticCase Case, CandidateTruth Truth) pair, AlertResult? alert, List<string> errors)
    {
        var (c, t) = pair;
        if (alert is null) return new(c, t, null, null, errors, false, null, "candidate: no alert", "-");
        if (alert.CandidateRows != t.CandidateRows) errors.Add("candidate:rows-not-folded");
        var condition = alert.Conditions.FirstOrDefault(x => x.Type == t.ListType);
        var conditionRight = condition is not null && (t.ConditionHolds ? condition.Status == ConditionStatus.Hit : condition.Status == ConditionStatus.NotHit);
        bool? stageRight = t.Stage is { } s ? condition?.LegalStage == s : null;
        return new(c, t, alert, Score(t, alert.Identity), errors, conditionRight, stageRight, Loss(t, alert.PairResult, alert, errors, condition, conditionRight), DataCarried(alert.Identity));
    }

    public static IdentityScore Score(CandidateTruth t, IdentityResult identity) =>
        ScoringRule.Identity(identity, entityRecord: false, ScoringRule.RecordSource(Aml.Core.SharedKernel.Ids.ProfileKey.Of(t.ProfileKey)));

    public static bool IsAutomatic(ScreeningAssessment? r) => r is ScreeningAssessment.Hit or ScreeningAssessment.NoHit or ScreeningAssessment.NotApplicable;

    private static string Loss(CandidateTruth t, ScreeningAssessment actual, AlertResult alert, List<string> errors, SourceCondition? condition, bool conditionRight)
    {
        var expected = t.Expected;
        if (actual == expected) return "right: " + actual;
        var wrong = IsAutomatic(actual) ? "WRONG " : "";
        if (errors.Count > 0) return wrong + "extraction: " + errors[0];
        if (!conditionRight) return wrong + "condition: " + ConditionLoss(condition, t.ConditionHolds);
        if (wrong.Length > 0) return wrong + $"identity: {alert.Identity.Decision} for {(t.SamePerson ? "the same person" : "another person")}";
        var id = alert.Identity;
        if (id.Decision == IdentityDecision.ProbableMatch) return t.SamePerson ? "identity: PROBABLE_MATCH, direct document match not established" : "identity: PROBABLE_MATCH for another person";
        return "identity: REVIEW, " + Stage3Reason(id);
    }

    private static string ConditionLoss(SourceCondition? condition, bool holds)
    {
        if (condition is null) return "list type not raised";
        return $"{condition.Type} {condition.Status}, truth {(holds ? "holds" : "does not hold")}";
    }

    private static string Stage3Reason(IdentityResult id)
    {
        if (id.HardConflict is { } hard)
            return HardConflictGate.ValidatedReasonCodes.Contains(hard) ? $"hard conflict {hard} downgraded (source quality)" : $"pending hard conflict {hard}";
        return id.Stage3Row switch
        {
            null when id.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) => "source quality downgrade",
            Stage3Rows.Conflict => "row 1 conflict " + id.ReasonCodes[0],
            Stage3Rows.PartialSupport => "row 5 partial support",
            Stage3Rows.NoSupport => "row 6 no support beyond the prerequisites",
            _ => $"row {id.Stage3Row}",
        };
    }

    private static readonly EvidenceGroup[] Carried =
    [
        EvidenceGroup.DateOfBirth, EvidenceGroup.Document, EvidenceGroup.Address, EvidenceGroup.Employment, EvidenceGroup.Relationship,
        EvidenceGroup.CompanyAssociation, EvidenceGroup.OtherIdentifier, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate,
    ];

    public static string DataCarried(IdentityResult id)
    {
        var n = Carried.Count(g => id.Evidence.GetValueOrDefault(g)?.Status is { } s && s is not (ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing));
        return n >= 2 ? "2+" : n.ToString(CultureInfo.InvariantCulture);
    }

    private static List<string> SubjectErrors(ExpectedSubject e, CaseInput input)
    {
        var s = input.Subject;
        var errors = new List<string>();
        if (!e.Names.All(s.Names.Contains)) errors.Add("subject:names");
        if (s.Gender != e.Gender) errors.Add("subject:gender");
        if (s.DateOfBirth != e.Dob) errors.Add("subject:dob");
        if (!s.Nationalities.Contains(e.Nationality)) errors.Add("subject:nationality");
        if (s.Identification?.Number != e.IdentificationNumber) errors.Add("subject:identification");
        return errors;
    }

    private static List<string> ProfileErrors(CandidateTruth t, CaseInput input)
    {
        if (!input.Profiles.TryGetValue(new(t.ProfileId), out var p)) return ["profile:not-read"];
        var e = t.Fields;
        var errors = new List<string>();
        if (!p.Names.ToHashSet().SetEquals(e.Names)) errors.Add("profile:names");
        if (p.Gender != e.Gender) errors.Add("profile:gender");
        if (!p.DatesOfBirth.SequenceEqual(e.Dobs)) errors.Add("profile:dob");
        if (!p.Citizenship.SequenceEqual(e.Citizenship)) errors.Add("profile:citizenship");
        if (!(p.Identifications ?? []).Select(d => d.Number).SequenceEqual(e.IdentificationNumbers)) errors.Add("profile:identification");
        if (p.OfficialList?.Status != e.OfficialListStatus) errors.Add("profile:official-list");
        if (e.NewsPublished is { } published && (input.NewsByProfileId.GetValueOrDefault(new ProfileId(t.ProfileId)) is not [var first, ..] || first.PublishedOn != published)) errors.Add("news:published");
        return errors;
    }

    public static AnalysisQuality Quality(IReadOnlyList<SyntheticCase> cases, DateOnly asOf, params RecordKind[] kinds)
    {
        var alerts = new List<Core.Cases.Explanation.AlertExplanation>();
        foreach (var c in cases.Where(c => kinds.Contains(c.Candidates[0].Kind)))
        {
            var input = TxtCaseReader.ReadFiles(c.Files);
            alerts.AddRange(Core.Cases.Explanation.ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: asOf), asOf: asOf).Alerts);
        }
        return AnalysisQuality.Of(alerts, [], 0);
    }
}
