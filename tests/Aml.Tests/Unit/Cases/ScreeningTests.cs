using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AssessmentPolicy), typeof(ResultLabels), typeof(RevisionChanges))]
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
        var a = AssessmentPolicy.Assess([Condition(type)], new IdentityResult(evidence, null, row, decision, []));
        Assert.Equal(priority, a.Priority);
        Assert.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile, a.ReasonCodes);
    }

    [Fact]
    public void not_hit_pep_beside_a_closed_adverse_media_pair_stays_no_hit()
    {
        var pair = AssessmentPolicy.Assess([Condition(ListType.Pep, ConditionStatus.NotHit), Condition(ListType.AdverseMedia)], Identity(IdentityDecision.NoMatch));
        Assert.Equal((ScreeningAssessment.NoHit, (ReviewPriority?)null), (pair.Result, pair.Priority));
        Assert.Empty(pair.ReasonCodes);
    }

    [Fact]
    public void not_hit_sanction_does_not_raise_priority()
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
        var condition = new SourceCondition(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, []);
        var pair = AssessmentPolicy.Assess([condition], new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, 6, decision, []));
        Assert.Equal((result, priority), (pair.Result, pair.Priority));
        Assert.Equal(status == ConditionStatus.Unknown ? new[] { AssessmentPolicy.SourceConditionUnknown } : [], pair.ReasonCodes);
    }

    [Fact]
    public void Missing_profile_makes_the_revision_not_evaluated()
    {
        var input = new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, false), new CandidateRow("張文華", new("2"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile("Special Interest Person (SIP)", "Fraud") }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);

        Assert.Equal(["DJ:2"], a.NotEvaluatedProfiles.Select(k => k.ToString()));
        Assert.Equal(ScreeningAssessment.NotEvaluated, CaseLifecycle.Aggregate(a));
    }

    private static PairSnapshot Pair(ScreeningAssessment result, IdentityDecision identity, params string[] reasons) => new(ProfileKey.Of("DJ:1"), result, Leaning.None, identity, reasons);

    [Fact]
    public void Revision_changes_list_each_transition_of_a_pair()
    {
        var was = Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A");
        IReadOnlyList<PairChange> Compare(params PairSnapshot[] now) => RevisionChanges.Compare([was], now, []);

        Assert.Empty(Compare(Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(new("2"), ProfileKey.Of("DJ:2"), PairChangeKind.Added, null, "NO_HIT")],
            Compare(was, new PairSnapshot(ProfileKey.Of("DJ:2"), ScreeningAssessment.NoHit, Leaning.None, IdentityDecision.NoMatch, [])));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.Removed, "REVIEW", null)], Compare());
        Assert.Empty(RevisionChanges.Compare([was], [], [ProfileKey.Of("DJ:1")]));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "NOT_APPLICABLE")],
            Compare(Pair(ScreeningAssessment.NotApplicable, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "PROBABLE_MATCH")],
            Compare(Pair(ScreeningAssessment.Review, IdentityDecision.ProbableMatch, "A")));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "NO_HIT"), new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "NO_MATCH")],
            Compare(Pair(ScreeningAssessment.NoHit, IdentityDecision.NoMatch, "A")));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ReasonsChanged, "A", "A,B")],
            Compare(Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A", "B")));
    }

    private static CaseAnalysis Reviewed(Leaning leaning) => new([new HitResult(Profile("Special Interest Person (SIP)", "Fraud"), 1, [],
        new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, 6, IdentityDecision.Review, [ReasonCodes.NoNonPrerequisiteSupport]),
        ScreeningAssessment.Review, ReviewPriority.Low, AssessmentPolicy.LeaningCode(leaning) is { } code ? [code] : [], leaning, new DispositionRecommendation(null, [], []))], [], []);

    [Theory]
    [InlineData(Leaning.TowardNoMatch)]
    [InlineData(Leaning.TowardMatch)]
    public void The_leanings_own_pair_code_is_no_change_and_a_worded_result_keeps_its_leaning(Leaning leans)
    {
        var leaning = RevisionChanges.Snapshot(Reviewed(leans));
        var key = ProfileKey.Of("DJ:1");

        Assert.Empty(RevisionChanges.Compare(RevisionChanges.Snapshot(Reviewed(Leaning.None)), leaning, []));
        Assert.Empty(RevisionChanges.Compare(leaning, RevisionChanges.Snapshot(Reviewed(Leaning.None)), []));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.Added, null, "REVIEW", ToLeaning: leans)], RevisionChanges.Compare([], leaning, []));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.Removed, "REVIEW", null, FromLeaning: leans)], RevisionChanges.Compare(leaning, [], []));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.ResultChanged, "NO_HIT", "REVIEW", ToLeaning: leans)],
            RevisionChanges.Compare([new PairSnapshot(key, ScreeningAssessment.NoHit, Leaning.None, IdentityDecision.Review, [ReasonCodes.NoNonPrerequisiteSupport])], leaning, []));
    }
}
