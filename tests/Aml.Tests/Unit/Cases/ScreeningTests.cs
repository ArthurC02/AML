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

/// <summary>Combination matrix per list type and Sanction/PEP policies, on minimal synthetic data.</summary>
[Unit(typeof(AssessmentPolicy), typeof(ResultLabels), typeof(RevisionChanges))]
public class ScreeningTests
{
    private static readonly PartialDate Dob = new(1980, 5, 20);

    private static ScreenedSubject Subject() =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string category, string? sub = null, OfficialListEntry? list = null,
        IReadOnlyList<PartialDate>? dobs = null, IReadOnlyList<ProfileRole>? roles = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs ?? [], ["TW"], [], [new SourceCategory(category, sub)], [], roles ?? [], [], list, [], []);

    private static HitResult Analyze(SourceProfile p, bool isRca = false) =>
        CaseAnalyzer.Analyze(new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, isRca)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []), TestDates.AsOf).Hits[0];

    [Theory]
    [InlineData(ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit)]
    [InlineData(ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review)]
    [InlineData(ConditionStatus.Hit, IdentityDecision.ProbableMatch, ScreeningAssessment.Review)]
    [InlineData(ConditionStatus.Hit, IdentityDecision.Match, ScreeningAssessment.Hit)]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.NoMatch, ScreeningAssessment.NotApplicable)]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.Review, ScreeningAssessment.NotApplicable)]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.ProbableMatch, ScreeningAssessment.NotApplicable)]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.Match, ScreeningAssessment.NotApplicable)]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.Review, ScreeningAssessment.Review)]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.ProbableMatch, ScreeningAssessment.Review)]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit)]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.Match, ScreeningAssessment.Review)]
    public void Combination_matrix(ConditionStatus status, IdentityDecision identity, ScreeningAssessment expected) =>
        Assert.Equal(expected, AssessmentPolicy.Combine(status, identity));

    // pipeline-api-and-batch.md#result-labels: one row per matrix cell; NOT_APPLICABLE is 不符合 (the user, 2026-12-09).
    [Theory]
    [InlineData(ConditionStatus.Hit, IdentityDecision.Match, "符合")]
    [InlineData(ConditionStatus.Hit, IdentityDecision.NoMatch, "不符合")]
    [InlineData(ConditionStatus.Hit, IdentityDecision.Review, "待審核")]
    [InlineData(ConditionStatus.Hit, IdentityDecision.ProbableMatch, "待審核")]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.Match, "待審核")]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.NoMatch, "不符合")]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.Review, "待審核")]
    [InlineData(ConditionStatus.Unknown, IdentityDecision.ProbableMatch, "待審核")]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.Match, "不符合")]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.NoMatch, "不符合")]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.Review, "不符合")]
    [InlineData(ConditionStatus.NotHit, IdentityDecision.ProbableMatch, "不符合")]
    public void Result_label_per_matrix_cell(ConditionStatus status, IdentityDecision identity, string expected) =>
        Assert.Equal(expected, ResultLabels.Of(AssessmentPolicy.Combine(status, identity)));

    // screening-and-sources.md#result-labels: a leaning REVIEW reads 不符合（待審核） (user, 2026-12-18); the leaning words no
    // other result, which keeps its own label.
    [Theory]
    [InlineData(ScreeningAssessment.Review, "不符合（待審核）")]
    [InlineData(ScreeningAssessment.Hit, "符合")]
    [InlineData(ScreeningAssessment.NoHit, "不符合")]
    [InlineData(ScreeningAssessment.NotApplicable, "不符合")]
    [InlineData(ScreeningAssessment.NotEvaluated, "待審核")]
    public void Only_a_REVIEW_is_worded_by_its_leaning(ScreeningAssessment result, string expected) =>
        Assert.Equal(expected, ResultLabels.Of(result, leansNoMatch: true));

    // Every result has a label, NOT_EVALUATED (a partial analysis) included; a value outside the enum throws; counts run
    // 符合, 待審核, 不符合, exactly three (pipeline-api-and-batch.md#result-labels).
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

    [Fact]
    public void Unmapped_category_is_unknown_and_goes_to_review()
    {
        var hit = Analyze(Profile("Special Interest Person (SIP)", "Regulatory Enforcement List"));
        var c = Assert.Single(hit.Conditions);
        Assert.Equal((ListType.Unknown, ConditionStatus.Unknown, ConditionBasis.Unmapped), (c.Type, c.Status, c.Basis));
        Assert.Equal(ScreeningAssessment.Review, hit.PairResult);
        Assert.Contains(AssessmentPolicy.SourceConditionUnknown, hit.PairReasonCodes);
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

    // Assess on one condition, a row per list type: an identity NO_MATCH gives NO_HIT whatever the list type (no blanket
    // human review, pipeline-api-and-batch.md#combination-matrix); what stays REVIEW keeps its priority (Sanction raised or PROBABLE_MATCH High).
    [Theory]
    [InlineData(ListType.Sanction, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Sanction, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Pep, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Rca, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Rca, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Sie, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.OfficialWantedList, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.OtherOfficialList, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.AdverseMedia, ConditionStatus.Hit, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.BankInternalList, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Unknown, ConditionStatus.Unknown, IdentityDecision.NoMatch, ScreeningAssessment.NoHit, null)]
    [InlineData(ListType.Sanction, ConditionStatus.NotHit, IdentityDecision.NoMatch, ScreeningAssessment.NotApplicable, null)]
    [InlineData(ListType.Sanction, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Sanction, ConditionStatus.Unknown, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.ProbableMatch, ScreeningAssessment.Review, ReviewPriority.High)]
    [InlineData(ListType.Pep, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.Low)]
    [InlineData(ListType.Rca, ConditionStatus.Unknown, IdentityDecision.Review, ScreeningAssessment.Review, ReviewPriority.Low)]
    [InlineData(ListType.AdverseMedia, ConditionStatus.Hit, IdentityDecision.ProbableMatch, ScreeningAssessment.Review, ReviewPriority.High)]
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
    public void Pep_and_rca_candidates_close_on_a_validated_hard_conflict_like_any_other()
    {
        // Chairman in 1990 while the customer was 10: a validated hard conflict excludes the identity whatever the list type.
        var roles = new[] { new ProfileRole("董事長", "某公司", new PartialDate(1990, 7)) };
        var pep = Analyze(Profile("Politically Exposed Person", "Former PEP", roles: roles));
        Assert.Equal(IdentityDecision.NoMatch, pep.Identity.Decision);
        Assert.Equal((ScreeningAssessment.NoHit, (ReviewPriority?)null), (pep.PairResult, pep.ReviewPriority));
        Assert.Empty(pep.PairReasonCodes);
        Assert.Equal("FORMER_PEP", pep.Conditions[0].PepType);

        var rca = Analyze(Profile("Special Interest Person (SIP)", "Fraud", roles: roles), isRca: true);
        Assert.Contains(rca.Conditions, c => c.Type == ListType.Rca && c.PepType == "RCA_UNCONFIRMED");
        Assert.Equal(ScreeningAssessment.NoHit, rca.PairResult);

        // The unconfirmed sanction (UNKNOWN) closes the same way and still says its condition is unknown.
        var sanction = Analyze(Profile("Sanctions Lists", roles: roles));
        Assert.Equal(ScreeningAssessment.NoHit, sanction.PairResult);
        Assert.Equal([AssessmentPolicy.SourceConditionUnknown], sanction.PairReasonCodes);

        Assert.Equal(ScreeningAssessment.NoHit, Analyze(Profile("Special Interest Person (SIP)", "Fraud", roles: roles)).PairResult);
    }

    [Fact]
    public void Review_priority_follows_the_stage_3_row_and_sanction()
    {
        Assert.Equal(ReviewPriority.High, Analyze(Profile("Special Interest Person (SIP)", "Fraud", dobs: [new PartialDate(1980)])).ReviewPriority); // row 4
        Assert.Equal(ReviewPriority.Low, Analyze(Profile("Special Interest Person (SIP)", "Fraud")).ReviewPriority);                          // row 6
        Assert.Equal(ReviewPriority.High, Analyze(Profile("Sanctions Lists")).ReviewPriority);                                              // Sanction
        Assert.Null(Analyze(Profile("Special Interest Person (SIP)", "Fraud", roles: [new ProfileRole("董事長", "某公司", new PartialDate(1990, 7))])).ReviewPriority);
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

    private static PairSnapshot Pair(ScreeningAssessment result, IdentityDecision identity, params string[] reasons) => new(ProfileKey.Of("DJ:1"), result, false, identity, reasons);

    [Fact]
    public void Revision_changes_list_each_transition_of_a_pair()
    {
        var was = Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A");
        IReadOnlyList<PairChange> Compare(params PairSnapshot[] now) => RevisionChanges.Compare([was], now);

        Assert.Empty(Compare(Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(new("2"), ProfileKey.Of("DJ:2"), PairChangeKind.Added, null, "NO_HIT")],
            Compare(was, new PairSnapshot(ProfileKey.Of("DJ:2"), ScreeningAssessment.NoHit, false, IdentityDecision.NoMatch, [])));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.Removed, "REVIEW", null)], Compare());
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "NOT_APPLICABLE")],
            Compare(Pair(ScreeningAssessment.NotApplicable, IdentityDecision.Review, "A")));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "PROBABLE_MATCH")],
            Compare(Pair(ScreeningAssessment.Review, IdentityDecision.ProbableMatch, "A")));
        // A result and identity that change together are both listed.
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "REVIEW", "NO_HIT"), new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "NO_MATCH")],
            Compare(Pair(ScreeningAssessment.NoHit, IdentityDecision.NoMatch, "A")));
        Assert.Equal([new PairChange(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ReasonsChanged, "A", "A,B")],
            Compare(Pair(ScreeningAssessment.Review, IdentityDecision.Review, "A", "B")));
    }

    private static CaseAnalysis Reviewed(bool leans) => new([new HitResult(Profile("Special Interest Person (SIP)", "Fraud"), 1, [],
        new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, 6, IdentityDecision.Review, [ReasonCodes.NoNonPrerequisiteSupport]),
        ScreeningAssessment.Review, ReviewPriority.Low, leans ? [AssessmentPolicy.ReviewLeansNoMatch] : [], leans, new DispositionRecommendation(null, [], []))], [], []);

    // screening-and-sources.md#leaning-of-a-review: the leaning changes only the wording, so a leaning that alone changes is
    // no change; a change that words a result carries the leaning of each side.
    [Fact]
    public void A_leaning_alone_is_no_change_and_a_worded_result_keeps_its_leaning()
    {
        var leaning = RevisionChanges.Snapshot(Reviewed(leans: true));
        var key = ProfileKey.Of("DJ:1");

        Assert.Empty(RevisionChanges.Compare(RevisionChanges.Snapshot(Reviewed(leans: false)), leaning));
        Assert.Empty(RevisionChanges.Compare(leaning, RevisionChanges.Snapshot(Reviewed(leans: false))));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.Added, null, "REVIEW", ToLeansNoMatch: true)], RevisionChanges.Compare([], leaning));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.Removed, "REVIEW", null, FromLeansNoMatch: true)], RevisionChanges.Compare(leaning, []));
        Assert.Equal([new PairChange(new("1"), key, PairChangeKind.ResultChanged, "NO_HIT", "REVIEW", ToLeansNoMatch: true)],
            RevisionChanges.Compare([new PairSnapshot(key, ScreeningAssessment.NoHit, false, IdentityDecision.Review, [ReasonCodes.NoNonPrerequisiteSupport])], leaning));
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

    [Fact]
    public void Article_22_1_foreign_pep_is_presumed_on_list_without_changing_identity()
    {
        var d = Recommend(["VN"], ["VN"], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Equal((Recommendation.OnList, DispositionPolicy.ForeignPepPresumption), (d.Recommendation, d.ReasonCodes[0]));
        Assert.Contains(DispositionPolicy.EmploymentRelevance, d.PendingChecks);
        Assert.Contains(DispositionPolicy.IdentityCheck, d.PendingChecks); // PEP without DOB and not RCA
    }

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

        // A PEP condition on the same Profile survives: the foreign presumption still applies.
        var withPep = Recommend(["VN"], ["VN"], IdentityDecision.Review,
            Condition(ListType.AdverseMedia, AmlRelevance.Unrelated), Condition(ListType.Pep));
        Assert.Equal(Recommendation.OnList, withPep.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated, DispositionPolicy.ForeignPepPresumption], withPep.ReasonCodes);

        var uncertain = Recommend(["TW"], ["TW"], IdentityDecision.Review, Condition(ListType.AdverseMedia, AmlRelevance.Uncertain));
        Assert.Equal((Recommendation?)null, uncertain.Recommendation);
        Assert.Equal([DispositionPolicy.NotDetermined], uncertain.ReasonCodes);
    }

    // Conditions as "Type/Status[/Relevance]"; nationality "" is missing.
    [Theory]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "", "", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Sanction/Hit", "AdverseMedia/Hit/Unrelated" }, Recommendation.OnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "AdverseMedia/Hit/Unrelated" }, Recommendation.NotOnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Pep/NotHit", "AdverseMedia/NotHit" }, Recommendation.NotOnList, new[] { "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Unknown" }, null, new[] { "ART22_NOT_DETERMINED" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new string[0], null, new[] { "ART22_NOT_DETERMINED" })]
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
    public void Identity_no_match_is_not_on_list_and_review_alone_gets_no_recommendation()
    {
        Assert.Equal(Recommendation.NotOnList, Recommend(["TW"], ["TW"], IdentityDecision.NoMatch, Condition(ListType.AdverseMedia)).Recommendation);
        Assert.Null(Recommend(["TW"], ["TW"], IdentityDecision.ProbableMatch, Condition(ListType.AdverseMedia)).Recommendation);
    }
}
