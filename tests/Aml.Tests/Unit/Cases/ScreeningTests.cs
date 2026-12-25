using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AssessmentPolicy), typeof(ResultLabels), typeof(RevisionChanges))]
public class ScreeningTests
{
    private static readonly PartialDate Dob = new(1980, 5, 20);

    private static ScreenedSubject Subject() =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string category, string? sub = null, OfficialListEntry? list = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory(category, sub)], [], [], [], list, [], []);

    private static HitResult Analyze(SourceProfile p) =>
        CaseAnalyzer.Analyze(new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []), TestDates.AsOf).Hits[0];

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
    public void Sanction_without_an_active_named_measure_is_unknown_not_hit()
    {
        var c = Assert.Single(Analyze(Profile("Sanctions Lists")).Conditions);
        Assert.Equal(ListType.Sanction, c.Type);
        Assert.Equal(ConditionStatus.Unknown, c.Status);
        Assert.Contains(SourceConditions.SanctionMeasureNotConfirmed, c.ReasonCodes);

        var active = Assert.Single(Analyze(Profile("Sanctions Lists", list: new OfficialListEntry("OFAC", "SDN List", "Active", null))).Conditions);
        Assert.Equal(ConditionStatus.Hit, active.Status);
        Assert.Equal("SDN List", active.Program);
        Assert.Equal("OFAC", active.Jurisdiction);
    }

    [Theory]
    [InlineData("Politically Exposed Person", "Family Member", "PEP_FAMILY")]
    [InlineData("Politically Exposed Person", "Close Associate", "PEP_CLOSE_ASSOCIATE")]
    [InlineData("Politically Exposed Person", "Former PEP", "FORMER_PEP")]
    [InlineData("Politically Exposed Person", null, null)]
    [InlineData("Relative or Close Associate (RCA)", "Spouse", "PEP_FAMILY")]
    [InlineData("Relative or Close Associate (RCA)", null, "RCA_UNCONFIRMED")]
    public void Pep_subtype_comes_from_the_subcategory(string category, string? sub, string? expected) =>
        Assert.Equal(expected, Assert.Single(SourceConditions.Determine(Profile(category, sub), false, null, TestDates.AsOf)).PepType);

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

    private static DispositionRecommendation Recommend(string[] subjectNationality, string[] profileCitizenship, IdentityDecision decision,
        params SourceCondition[] conditions)
    {
        var subject = Subject() with { Nationalities = subjectNationality };
        var profile = Profile("Politically Exposed Person") with { Citizenship = profileCitizenship };
        var identity = new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, 6, decision, []);
        return DispositionPolicy.Recommend(subject, profile, conditions, identity, hasNews: false, TestDates.AsOf);
    }

    private static SourceCondition Condition(ListType type, AmlRelevance? relevance = null) =>
        new(type, ConditionStatus.Hit, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, relevance, SourceConditions.PolicyVersion, []);

    [Theory]
    [InlineData("TW", "VN")]
    [InlineData("VN", "TW")]
    public void Article_22_1_never_applies_when_either_side_is_taiwanese(string subject, string profile)
    {
        var d = Recommend([subject], [profile], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Null(d.Recommendation);
        Assert.DoesNotContain(DispositionPolicy.ConfirmNationality, d.PendingChecks);
    }

    [Fact]
    public void Article_22_1_with_missing_or_ambiguous_nationality_needs_confirmation()
    {
        var missing = Recommend([], ["VN"], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Null(missing.Recommendation);
        Assert.Equal(DispositionPolicy.ConfirmNationality, missing.PendingChecks[0]);
        Assert.Null(Recommend(["VN"], ["MYANMAR (BURMA)"], IdentityDecision.Review, Condition(ListType.Pep)).Recommendation);
    }

    [Fact]
    public void Article_22_2_sets_aside_only_the_unrelated_adverse_media_condition()
    {
        var alone = Recommend(["TW"], ["TW"], IdentityDecision.Review, Condition(ListType.AdverseMedia, AmlRelevance.Unrelated));
        Assert.Equal((Recommendation.NotOnList, DispositionPolicy.AdverseUnrelated), (alone.Recommendation, alone.ReasonCodes[0]));

        var withPep = Recommend(["VN"], ["VN"], IdentityDecision.Review,
            Condition(ListType.AdverseMedia, AmlRelevance.Unrelated), Condition(ListType.Pep));
        Assert.Equal(Recommendation.OnList, withPep.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated, DispositionPolicy.ForeignPepPresumption], withPep.ReasonCodes);

        var uncertain = Recommend(["TW"], ["TW"], IdentityDecision.Review, Condition(ListType.AdverseMedia, AmlRelevance.Uncertain));
        Assert.Equal((Recommendation?)null, uncertain.Recommendation);
        Assert.Equal([DispositionPolicy.NotDetermined], uncertain.ReasonCodes);
    }

    [Theory]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "", "", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Sanction/Hit", "AdverseMedia/Hit/Unrelated" }, Recommendation.OnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "AdverseMedia/Hit/Unrelated" }, Recommendation.NotOnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Pep/NotHit", "AdverseMedia/NotHit" }, Recommendation.NotOnList, new[] { "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Unknown" }, null, new[] { "ART22_NOT_DETERMINED" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Sanction/Hit", "Pep/Unknown" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.ProbableMatch, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_FOREIGN_PEP_PRESUMPTION" })]
    [InlineData(IdentityDecision.Review, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_FOREIGN_PEP_PRESUMPTION" })]
    [InlineData(IdentityDecision.ProbableMatch, "TW", "TW", new[] { "Sanction/Hit" }, null, new[] { "ART22_NOT_DETERMINED" })]
    public void Article_22_default_rows_by_identity(IdentityDecision decision, string subject, string profile, string[] conditions,
        Recommendation? expected, string[] reasons)
    {
        static SourceCondition Parse(string c)
        {
            var p = c.Split('/');
            return Condition(Enum.Parse<ListType>(p[0]), p.Length > 2 ? Enum.Parse<AmlRelevance>(p[2]) : null) with { Status = Enum.Parse<ConditionStatus>(p[1]) };
        }
        string[] Nationality(string code) => code.Length == 0 ? [] : [code];

        var d = Recommend(Nationality(subject), Nationality(profile), decision, [.. conditions.Select(Parse)]);
        Assert.Equal(expected, d.Recommendation);
        Assert.Equal(reasons, d.ReasonCodes);
        Assert.DoesNotContain(DispositionPolicy.ConfirmNationality, d.PendingChecks);
    }

    [Theory]
    [InlineData(IdentityDecision.Match, new[] { "ART22_NOT_DETERMINED" })]
    [InlineData(IdentityDecision.ProbableMatch, new[] { "ART22_RULING_20261014_MAY_APPLY", "ART22_NOT_DETERMINED" })]
    public void The_2026_10_14_ruling_flag_is_never_on_a_match(IdentityDecision decision, string[] reasons)
    {
        var identity = new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, Stage3Rows.NoSupport, decision, [ReasonCodes.NoBilateralDirectIdentifier]);
        var d = DispositionPolicy.Recommend(Subject() with { Nationalities = ["TW"] }, Profile("Sanctions Lists"),
            [Condition(ListType.Sanction) with { Status = ConditionStatus.Unknown }], identity, hasNews: false, TestDates.AsOf);
        Assert.Equal(reasons, d.ReasonCodes);
    }

    [Fact]
    public void Identity_no_match_is_not_on_list() =>
        Assert.Equal(Recommendation.NotOnList, Recommend(["TW"], ["TW"], IdentityDecision.NoMatch, Condition(ListType.AdverseMedia)).Recommendation);
}
