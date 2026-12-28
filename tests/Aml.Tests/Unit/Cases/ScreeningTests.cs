using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AssessmentPolicy), typeof(ResultLabels), typeof(Alert), typeof(RevisionChanges))]
public class ScreeningTests
{
    [Theory]
    [MemberData(nameof(CombinationMatrix.Cells), MemberType = typeof(CombinationMatrix))]
    public void Combination_matrix(ConditionStatus status, IdentityDecision identity, ScreeningAssessment expected) =>
        Assert.Equal(expected, AssessmentPolicy.Combine(status, identity));

    [Theory]
    [InlineData(ScreeningAssessment.Review, Leaning.TowardNoMatch, "不符合（待審核）")]
    [InlineData(ScreeningAssessment.Review, Leaning.TowardMatch, "符合（待審核）")]
    [InlineData(ScreeningAssessment.Review, Leaning.None, "待審核")]
    [InlineData(ScreeningAssessment.Hit, Leaning.TowardNoMatch, "符合")]
    [InlineData(ScreeningAssessment.NoHit, Leaning.TowardMatch, "不符合")]
    public void Only_a_REVIEW_is_worded_by_its_leaning(ScreeningAssessment result, Leaning leaning, string expected) =>
        Assert.Equal(expected, ResultLabels.Of(result, leaning));

    [Fact]
    public void Every_result_has_a_label_and_the_labels_have_one_order()
    {
        Assert.Equal(["不符合", "不符合", "待審核", "符合", "待審核"], Enum.GetValues<ScreeningAssessment>().Select(ResultLabels.Of));
        Assert.ThrowsAny<InvalidOperationException>(() => ResultLabels.Of((ScreeningAssessment)99));
        Assert.Equal(["符合", "待審核", "不符合"], ResultLabels.InOrder);
    }

    [Fact]
    public void One_unknown_condition_among_hits_is_reported() =>
        Assert.Equal([AssessmentPolicy.SourceConditionUnknown],
            AssessmentPolicy.Assess([Condition(ListType.AdverseMedia), Condition(ListType.Pep, ConditionStatus.Unknown)], Identity()).ReasonCodes);

    [Theory]
    [InlineData(IdentityDecision.ProbableMatch, 2, ReviewPriority.High)]
    [InlineData(IdentityDecision.Review, 5, ReviewPriority.Normal)]
    [InlineData(IdentityDecision.Review, 6, ReviewPriority.Low)]
    public void Review_priority_follows_the_stage_3_row(IdentityDecision decision, int row, ReviewPriority priority) =>
        Assert.Equal(priority, AssessmentPolicy.Assess([Condition(ListType.AdverseMedia)], Identity(decision, row)).Priority);

    [Theory]
    [InlineData(ListType.AdverseMedia, IdentityDecision.ProbableMatch, 4, ReviewPriority.Normal)]
    [InlineData(ListType.Sanction, IdentityDecision.ProbableMatch, 4, ReviewPriority.High)]
    [InlineData(ListType.AdverseMedia, IdentityDecision.NoMatch, 6, null)]
    public void News_that_disagrees_with_the_profile_is_told_and_lowers_a_probable_match(ListType type, IdentityDecision decision, int row, ReviewPriority? priority)
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.StatedBirthDate] = new(EvidenceGroup.StatedBirthDate, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.NewsBirthDateDifference, null),
        };
        var a = AssessmentPolicy.Assess([Condition(type)], IdentityResults.Of(decision, row, evidence));
        Assert.Equal(priority, a.Priority);
        Assert.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile, a.ReasonCodes);
    }

    [Fact]
    public void A_not_hit_pep_beside_a_closed_adverse_media_pair_stays_no_hit()
    {
        var pair = AssessmentPolicy.Assess([Condition(ListType.Pep, ConditionStatus.NotHit), Condition(ListType.AdverseMedia)], Identity(IdentityDecision.NoMatch));
        Assert.Equal((ScreeningAssessment.NoHit, (ReviewPriority?)null), (pair.Result, pair.Priority));
        Assert.Empty(pair.ReasonCodes);
    }

    [Fact]
    public void A_not_hit_sanction_does_not_raise_priority()
    {
        var pair = AssessmentPolicy.Assess([Condition(ListType.Sanction, ConditionStatus.NotHit), Condition(ListType.AdverseMedia)], Identity());
        Assert.Equal((ScreeningAssessment.Review, ReviewPriority.Low), (pair.Result, pair.Priority));
    }

    [Theory]
    [InlineData(ListType.Sanction, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Sanction, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Rca, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Sanction, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Sanction, ConditionStatus.Unknown, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.ProbableMatch, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.Low)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.Match, ScreeningAssessment.Hit, null)]
    [InlineData(ListType.Pep, ConditionStatus.NotHit, IdentityDecision.Match, ScreeningAssessment.NotApplicable, null)]
    [InlineData(ListType.Pep, ConditionStatus.Unknown, IdentityDecision.Match, ScreeningAssessment.Review, ReviewPriority.High)]
    public void Pair_result_per_list_type(ListType type, ConditionStatus status, IdentityDecision decision, ScreeningAssessment result, ReviewPriority? priority)
    {
        var condition = new SourceCondition(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, []);
        var pair = AssessmentPolicy.Assess([condition], Identity(decision));
        Assert.Equal((result, priority), (pair.Result, pair.Priority));
        Assert.Equal(status == ConditionStatus.Unknown ? new[] { AssessmentPolicy.SourceConditionUnknown } : [], pair.ReasonCodes);
    }

    [Fact]
    public void Missing_profile_makes_the_revision_not_evaluated()
    {
        var input = new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null), new CandidateRow("張文華", new("2"), null)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile("Special Interest Person (SIP)", "Fraud") }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);

        Assert.Equal(["DJ:2"], a.NotEvaluatedProfiles.Select(k => k.ToString()));
        Assert.Equal(ScreeningAssessment.NotEvaluated, a.CaseResult());
    }

    private static Alert Alert(ScreeningAssessment result, IdentityDecision identity, params string[] reasons) =>
        new(Profile("Special Interest Person (SIP)", "Fraud"), 1, [], Identity(identity), result, null, reasons, Leaning.None, new DispositionRecommendation(null, [], []));

    private static CaseAnalysis Analysis(params Alert[] alerts) => new(alerts, [], []);

    [Fact]
    public void Revision_changes_list_each_transition_of_a_pair()
    {
        var (key, other) = (ProfileKey.Of("DJ:1"), ProfileKey.Of("DJ:2"));
        var was = Alert(ScreeningAssessment.Review, IdentityDecision.Review, "A");
        IReadOnlyList<PairChange> Compare(params Alert[] now) => RevisionChanges.Compare(Analysis(was), Analysis(now));

        Assert.Empty(Compare(Alert(ScreeningAssessment.Review, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(other, PairChangeKind.Added, null, "NO_HIT")],
            Compare(was, Alert(ScreeningAssessment.NoHit, IdentityDecision.NoMatch) with { Profile = Profile("Sanctions Lists") with { ProfileKey = other } }));
        Assert.Equal([new PairChange(key, PairChangeKind.Removed, "REVIEW", null)], Compare());
        Assert.Empty(RevisionChanges.Compare(Analysis(was), new([], [key], [])));
        Assert.Equal([new PairChange(key, PairChangeKind.ResultChanged, "REVIEW", "NOT_APPLICABLE")],
            Compare(Alert(ScreeningAssessment.NotApplicable, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(key, PairChangeKind.IdentityChanged, "REVIEW", "PROBABLE_MATCH"),
                new PairChange(key, PairChangeKind.ReasonsChanged, "NO_NON_PREREQUISITE_SUPPORT,A", "UNIQUE_IDENTIFIER_AGREEMENT,A")],
            Compare(Alert(ScreeningAssessment.Review, IdentityDecision.ProbableMatch, "A")));
        Assert.Equal([new PairChange(key, PairChangeKind.ResultChanged, "REVIEW", "NO_HIT"), new PairChange(key, PairChangeKind.IdentityChanged, "REVIEW", "NO_MATCH"),
                new PairChange(key, PairChangeKind.ReasonsChanged, "NO_NON_PREREQUISITE_SUPPORT,A", "FS_WEIGHT_NO_MATCH,NO_NON_PREREQUISITE_SUPPORT,A")],
            Compare(Alert(ScreeningAssessment.NoHit, IdentityDecision.NoMatch, "A")));
        Assert.Equal([new PairChange(key, PairChangeKind.ReasonsChanged, "NO_NON_PREREQUISITE_SUPPORT,A", "NO_NON_PREREQUISITE_SUPPORT,A,B")],
            Compare(Alert(ScreeningAssessment.Review, IdentityDecision.Review, "A", "B")));
    }

    [Theory]
    [InlineData(Leaning.TowardNoMatch, "REVIEW_LEANS_NO_MATCH")]
    [InlineData(Leaning.TowardMatch, "REVIEW_LEANS_MATCH")]
    public void The_leanings_own_pair_code_is_no_change_and_a_worded_result_keeps_its_leaning(Leaning leans, string code)
    {
        var leaning = Analysis(Alert(ScreeningAssessment.Review, IdentityDecision.Review, code) with { Leaning = leans });
        var plain = Analysis(Alert(ScreeningAssessment.Review, IdentityDecision.Review));
        var key = ProfileKey.Of("DJ:1");

        Assert.Empty(RevisionChanges.Compare(plain, leaning));
        Assert.Empty(RevisionChanges.Compare(leaning, plain));
        Assert.Equal([new PairChange(key, PairChangeKind.Added, null, "REVIEW", ToLeaning: leans)], RevisionChanges.Compare(null, leaning));
        Assert.Equal([new PairChange(key, PairChangeKind.Removed, "REVIEW", null, FromLeaning: leans)], RevisionChanges.Compare(leaning, Analysis()));
        Assert.Equal([new PairChange(key, PairChangeKind.ResultChanged, "NO_HIT", "REVIEW", ToLeaning: leans)],
            RevisionChanges.Compare(Analysis(Alert(ScreeningAssessment.NoHit, IdentityDecision.Review)), leaning));
    }
}
