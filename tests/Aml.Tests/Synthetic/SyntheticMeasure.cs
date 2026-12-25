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

/// <summary>One candidate through the chain: what the product gave, the evidence score of the pair, and where it was lost.</summary>
public sealed record PairOutcome(SyntheticCase Case, CandidateTruth Truth, HitResult? Hit, IdentityScore? Score, IReadOnlyList<string> FieldErrors,
    bool ConditionRight, bool? StageRight, string Loss, string DataCarried);

/// <summary>
/// Runs every synthetic Case through the product's readers (TxtCaseReader, HtmlExport) and CaseAnalyzer, as CaseService
/// does, and scores it against the truth at each stage of the chain; the evidence score is kept beside it as a description.
/// </summary>
public static class SyntheticMeasure
{
    public static IReadOnlyList<PairOutcome> Run(IReadOnlyList<SyntheticCase> cases, DateOnly asOf, IReadOnlyList<IStageReader>? stageReaders = null)
    {
        var outcomes = new List<PairOutcome>();
        foreach (var c in cases)
        {
            CaseInput input;
            try
            {
                input = TxtCaseReader.ReadFiles(c.Files);
            }
            catch (CaseInputException e)
            {
                outcomes.AddRange(c.Candidates.Select(t => new PairOutcome(c, t, null, null, [$"ingest:{e.File}:{e.Problem}"], false, null, "extraction: Case not ingested", "-")));
                continue;
            }
            var analysis = CaseAnalyzer.Analyze(input, asOf: asOf, stageReaders: stageReaders);
            var subjectErrors = SubjectErrors(c.Subject, input);
            foreach (var t in c.Candidates)
            {
                var errors = subjectErrors.Concat(ProfileErrors(t, input)).ToList();
                var hit = analysis.Hits.FirstOrDefault(h => h.Profile.ProfileKey.ToString() == t.ProfileKey);
                if (hit is null)
                {
                    outcomes.Add(new(c, t, null, null, errors, false, null, "candidate: no hit", "-"));
                    continue;
                }
                if (hit.CandidateRows != t.CandidateRows) errors.Add("candidate:rows-not-folded");
                var condition = hit.Conditions.FirstOrDefault(x => x.Type == t.ListType);
                var conditionRight = condition is not null && (t.ConditionHolds ? condition.Status == ConditionStatus.Hit : condition.Status == ConditionStatus.NotHit);
                bool? stageRight = t.Stage is { } s ? condition?.LegalStage == s : null;
                outcomes.Add(new(c, t, hit, Score(t, hit.Identity), errors, conditionRight, stageRight,
                    Loss(t, hit.PairResult, hit, errors, condition, conditionRight), DataCarried(hit.Identity)));
            }
        }
        return outcomes;
    }

    /// <summary>
    /// The identity score the product's explanation gives the pair (ScoringRule.Account): one pair has one score. The product
    /// does not record whether an attached item is a press release or a court text, so every stated value counts at the news
    /// factor here too. The generated records are Person records.
    /// </summary>
    public static IdentityScore Score(CandidateTruth t, IdentityResult identity, ScoringPolicy? policy = null) =>
        ScoringRule.Account(identity, [], entityRecord: false, fromPage: Aml.Core.SharedKernel.Ids.ProfileKey.Of(t.ProfileKey).IsOfDocument, policy).Identity;

    public static bool IsAutomatic(ScreeningAssessment? r) => r is ScreeningAssessment.Hit or ScreeningAssessment.NoHit or ScreeningAssessment.NotApplicable;

    /// <summary>
    /// "right: …" for a correct automatic end result; otherwise the first stage of the chain that lost it: extraction,
    /// candidate, condition, then identity (wrong, or undecided and why).
    /// </summary>
    private static string Loss(CandidateTruth t, ScreeningAssessment actual, HitResult hit, List<string> errors, SourceCondition? condition, bool conditionRight)
    {
        var expected = t.Expected;
        if (actual == expected) return "right: " + actual;
        var wrong = IsAutomatic(actual) ? "WRONG " : "";
        if (errors.Count > 0) return wrong + "extraction: " + errors[0];
        if (!conditionRight) return wrong + "condition: " + (condition is null ? "list type not raised" : $"{condition.Type} {condition.Status}, truth {(t.ConditionHolds ? "holds" : "does not hold")}");
        if (wrong.Length > 0) return wrong + $"identity: {hit.Identity.Decision} for {(t.SamePerson ? "the same person" : "another person")}";
        var id = hit.Identity;
        if (id.Decision == IdentityDecision.ProbableMatch) return t.SamePerson ? "identity: PROBABLE_MATCH, direct document match not established" : "identity: PROBABLE_MATCH for another person";
        return "identity: REVIEW, " + Stage3Reason(id);
    }

    private static string Stage3Reason(IdentityResult id) => id.HardConflict is { } hard
            ? HardConflictGate.ValidatedReasonCodes.Contains(hard) ? $"hard conflict {hard} downgraded (source quality)" : $"pending hard conflict {hard}"
        : id.Stage3Row is null && id.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? "source quality downgrade"
        : id.Stage3Row switch
        {
            Stage3Rows.Conflict => "row 1 conflict " + id.ReasonCodes[0],
            Stage3Rows.PartialSupport => "row 5 partial support",
            Stage3Rows.NoSupport => "row 6 no support beyond the prerequisites",
            _ => $"row {id.Stage3Row}",
        };

    private static readonly EvidenceGroup[] Carried =
    [
        EvidenceGroup.DateOfBirth, EvidenceGroup.Document, EvidenceGroup.Address, EvidenceGroup.Employment, EvidenceGroup.Relationship,
        EvidenceGroup.CompanyAssociation, EvidenceGroup.OtherIdentifier, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate,
    ];

    /// <summary>How many groups beyond the prerequisites both sides carry: 0, 1, 2+.</summary>
    public static string DataCarried(IdentityResult id)
    {
        var n = Carried.Count(g => id.Evidence.GetValueOrDefault(g)?.Status is { } s && s is not (ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing));
        return n >= 2 ? "2+" : n.ToString(CultureInfo.InvariantCulture);
    }

    // ---- Extraction: what the readers got, against what the generator wrote ----

    private static List<string> SubjectErrors(ExpectedSubject e, CaseInput input)
    {
        var s = input.Subject;
        var errors = new List<string>();
        if (!e.Names.All(s.Names.Contains)) errors.Add("subject:names");
        if (s.Gender != e.Gender) errors.Add("subject:gender");
        if (s.DateOfBirth != e.Dob) errors.Add("subject:dob");
        if (!s.Nationalities.Contains(e.Nationality)) errors.Add("subject:nationality");
        if (s.Document?.Number != e.DocumentNumber) errors.Add("subject:document");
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
        if (!(p.Documents ?? []).Select(d => d.Number).SequenceEqual(e.DocumentNumbers)) errors.Add("profile:document");
        if (p.OfficialList?.Status != e.OfficialListStatus) errors.Add("profile:official-list");
        if (e.NewsPublished is { } published && (input.NewsByProfileId.GetValueOrDefault(new ProfileId(t.ProfileId)) is not [var first, ..] || first.PublishedOn != published)) errors.Add("news:published");
        return errors;
    }

    /// <summary>The comparison-cell rates of the Cases whose first Profile is of these kinds, as AnalysisQuality computes them for a revision.</summary>
    public static AnalysisQuality Quality(IReadOnlyList<SyntheticCase> cases, DateOnly asOf, params RecordKind[] kinds)
    {
        var hits = new List<Core.Cases.Explanation.HitExplanation>();
        foreach (var c in cases.Where(c => kinds.Contains(c.Candidates[0].Kind)))
        {
            var input = TxtCaseReader.ReadFiles(c.Files);
            hits.AddRange(Core.Cases.Explanation.ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: asOf), asOf: asOf).Hits);
        }
        return AnalysisQuality.Of(hits, [], 0);
    }
}
