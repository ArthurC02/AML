using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// docs/domain/screening-and-sources.md#leaning-of-a-review, a row per cell of its table: the leaning adds its code and
/// changes neither the result nor the priority. Invented persons: the customer 張文華, a man born 1980-05-20, Taiwanese.
/// </summary>
[Unit(typeof(AssessmentPolicy), typeof(ExplanationBuilder), typeof(CaseReport))]
public class ReviewLeaningTests
{
    private static IdentityResult Identity(IdentityDecision decision, bool against) =>
        new(new Dictionary<EvidenceGroup, Evidence>(), null, 6, decision,
            against ? [ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.EvidenceAgainstWithoutSupport] : [ReasonCodes.NoNonPrerequisiteSupport]);

    private static SourceCondition Condition(ListType type, ConditionStatus status) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, []);

    [Theory]
    [InlineData("adverse media HIT", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData("adverse media UNKNOWN", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData("adverse media and a NOT_HIT Sanction", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.Low, true)]
    [InlineData("adverse media and a raised Sanction", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.High, false)]
    [InlineData("adverse media and a raised PEP", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData("Sanction only", IdentityDecision.Review, true, ScreeningAssessment.Review, ReviewPriority.High, false)]
    [InlineData("adverse media NOT_HIT only", IdentityDecision.Review, true, ScreeningAssessment.NotApplicable, null, false)]
    [InlineData("adverse media HIT", IdentityDecision.Review, false, ScreeningAssessment.Review, ReviewPriority.Low, false)]
    [InlineData("adverse media HIT", IdentityDecision.ProbableMatch, true, ScreeningAssessment.Review, ReviewPriority.High, false)]
    public void Only_adverse_media_behind_a_REVIEW_with_evidence_against_leans(string cell, IdentityDecision decision, bool against,
        ScreeningAssessment result, ReviewPriority? priority, bool leans)
    {
        SourceCondition[] conditions = cell switch
        {
            "adverse media UNKNOWN" => [Condition(ListType.AdverseMedia, ConditionStatus.Unknown)],
            "adverse media and a NOT_HIT Sanction" => [Condition(ListType.AdverseMedia, ConditionStatus.Hit), Condition(ListType.Sanction, ConditionStatus.NotHit)],
            "adverse media and a raised Sanction" => [Condition(ListType.AdverseMedia, ConditionStatus.Hit), Condition(ListType.Sanction, ConditionStatus.Unknown)],
            "adverse media and a raised PEP" => [Condition(ListType.AdverseMedia, ConditionStatus.Hit), Condition(ListType.Pep, ConditionStatus.Hit)],
            "Sanction only" => [Condition(ListType.Sanction, ConditionStatus.Hit)],
            "adverse media NOT_HIT only" => [Condition(ListType.AdverseMedia, ConditionStatus.NotHit)],
            _ => [Condition(ListType.AdverseMedia, ConditionStatus.Hit)],
        };
        var pair = AssessmentPolicy.Assess(conditions, Identity(decision, against));
        Assert.Equal((result, priority, leans), (pair.Result, pair.Priority, pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansNoMatch)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_summary_and_the_report_word_a_leaning_REVIEW_as_not_matching_under_review(bool statedDifference)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        IReadOnlyList<NewsItem> news = [new("1", null, "標題", "某報", new PartialDate(2026, 11, 20), statedDifference ? "張文華（女）涉嫌詐欺。" : "張文華涉嫌詐欺。")];
        var input = new CaseInput(s, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = news }, []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 16));
        var explanation = ExplanationBuilder.Build(input, analysis);
        var hit = Assert.Single(explanation.Hits);
        var t0 = new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
        var hits = CaseReport.Of(new CaseRecord("c1", "s1", "e1", CaseStatus.Open, 1, 1, t0, t0),
            new AnalysisRecord("c1", 1, ScreeningAssessment.Review, analysis, explanation, null, null, t0), ReportView.Summary).Tables.Single(t => t.Name == "命中");
        var row = Assert.Single(hits.Rows);
        object? Cell(string header) => row[hits.Columns.Select(c => c.Header).ToList().IndexOf(header)];

        Assert.Contains(statedDifference ? "；對外結果：不符合（待審核）（REVIEW），" : "；對外結果：待審核（REVIEW），", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal(statedDifference ? 1 : 0, hit.Summary.Conclusion.Split("傾向不符合（REVIEW_LEANS_NO_MATCH）").Length - 1);
        Assert.Equal((statedDifference ? "不符合（待審核）" : "待審核", "REVIEW"), (Cell("結果"), Cell("結果代碼")));
    }
}
