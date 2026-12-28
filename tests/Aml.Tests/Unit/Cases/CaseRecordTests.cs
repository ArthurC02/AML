using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using static Aml.Tests.CaseRevisions;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseRecord), typeof(CaseAnalysis))]
public sealed class CaseRecordTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static CaseRecord At(CaseStatus status, int current, int? effective) => new(new("c1"), "s", new("e"), status, current, effective, T0, T0);

    [Theory]
    [InlineData("", 0, null)]
    [InlineData("C", 1, 1)]
    [InlineData("I", 1, null)]
    [InlineData("II", 2, null)]
    [InlineData("IC", 2, 2)]
    [InlineData("CI", 2, 1)]
    [InlineData("CIC", 3, 3)]
    public void Only_a_complete_revision_becomes_effective(string analyses, int current, int? effective)
    {
        var c = After([.. analyses.Select(a => a == 'C' ? Complete : Incomplete)]);

        Assert.Equal(new CaseRecord(c.CaseId, c.SubjectRef, c.TriggerEventId, effective is null ? CaseStatus.Open : CaseStatus.Closed, current, effective, c.CreatedAt, c.UpdatedAt), c);
        Assert.Equal((current > 0, effective < current), (c.HasRevision(), c.HasNewerIncompleteRevision()));
    }

    [Fact]
    public void An_accepted_analysis_keeps_what_the_case_is_and_stamps_its_time()
    {
        var opened = Opened("c1");
        var analysis = opened.Next(Complete);

        var accepted = opened.Accept(analysis);

        Assert.Equal((opened.CaseId, opened.SubjectRef, opened.TriggerEventId, opened.CreatedAt), (accepted.CaseId, accepted.SubjectRef, accepted.TriggerEventId, accepted.CreatedAt));
        Assert.Equal((opened.CreatedAt, analysis.CreatedAt), (opened.UpdatedAt, accepted.UpdatedAt));
    }

    [Theory]
    [InlineData(CaseStatus.Open, 2, null, true)]
    [InlineData(CaseStatus.Closed, 3, 3, true)]
    [InlineData(CaseStatus.InReview, 3, 1, true)]
    [InlineData(CaseStatus.InReview, 0, null, false)]
    [InlineData(CaseStatus.Closed, 1, null, false)]
    [InlineData(CaseStatus.Open, 1, 1, false)]
    [InlineData(CaseStatus.InReview, 1, 2, false)]
    [InlineData(CaseStatus.InReview, 1, 0, false)]
    [InlineData(CaseStatus.Open, -1, null, false)]
    public void A_case_is_not_built_in_a_state_the_rules_exclude(CaseStatus status, int current, int? effective, bool built) =>
        Assert.Equal(built, Record.Exception(() => At(status, current, effective)) is not ArgumentException);

    [Theory]
    [InlineData("c1", 3, ScreeningAssessment.NoHit, true)]
    [InlineData("c2", 3, ScreeningAssessment.NoHit, false)]
    [InlineData("c1", 2, ScreeningAssessment.NoHit, false)]
    [InlineData("c1", 4, ScreeningAssessment.NoHit, false)]
    [InlineData("c1", 3, ScreeningAssessment.Hit, false)]
    public void A_case_accepts_only_its_own_next_revision_with_the_result_of_its_analysis(string caseId, int revision, ScreeningAssessment caseResult, bool accepted)
    {
        var analysis = new AnalysisRecord(new(caseId), revision, caseResult, Complete, null, null, null, T0);

        Assert.Equal(accepted, Record.Exception(() => At(CaseStatus.InReview, 2, 2).Accept(analysis)) is not ArgumentException);
    }

    private static AlertResult Pair(ScreeningAssessment result, IdentityResult? identity = null) =>
        new(new SourceProfile(ProfileKey.Of("DJ:1"), null, ["王大明"], [], [], [], [], [], [], [], null, [], []), 1, [],
            identity ?? IdentityResults.Undecided(), result, null, [], Leaning.None, new DispositionRecommendation(null, [], []));

    private static AlertResult Validated() => Pair(ScreeningAssessment.NoHit, IdentityResult.ExcludedByGate(IdentityResults.NoEvidence, ReasonCodes.GenderConflict));

    [Theory]
    [InlineData("no alerts", "OPEN", "CLOSED")]
    [InlineData("all not applicable", "OPEN", "CLOSED")]
    [InlineData("review", "OPEN", "IN_REVIEW")]
    [InlineData("hit", "CLOSED", "IN_REVIEW")]
    [InlineData("validated no hit", "IN_REVIEW", "CLOSED")]
    [InlineData("match weight no hit", "OPEN", "CLOSED")]
    [InlineData("no hit by no automatic rule", "OPEN", "IN_REVIEW")]
    [InlineData("not evaluated", "CLOSED", "CLOSED")]
    [InlineData("not evaluated", "IN_REVIEW", "IN_REVIEW")]
    [InlineData("not evaluated", "OPEN", "OPEN")]
    public void The_status_after_an_analysis(string scenario, string current, string expected)
    {
        AlertResult[] alerts = scenario switch
        {
            "no alerts" => [],
            "all not applicable" => [Pair(ScreeningAssessment.NotApplicable), Pair(ScreeningAssessment.NotApplicable)],
            "review" => [Validated(), Pair(ScreeningAssessment.Review)],
            "hit" => [Pair(ScreeningAssessment.Hit)],
            "validated no hit" => [Validated(), Pair(ScreeningAssessment.NotApplicable)],
            "match weight no hit" => [Pair(ScreeningAssessment.NoHit, IdentityResults.Of(IdentityDecision.NoMatch))],
            "no hit by no automatic rule" => [Validated(), Pair(ScreeningAssessment.NoHit)],
            _ => [Validated()],
        };
        var analysis = new CaseAnalysis(alerts, scenario == "not evaluated" ? [ProfileKey.Of("DJ:9")] : [], []);
        var status = EnumCodes.ParseCode<CaseStatus>(current);
        var c = status == CaseStatus.Open ? Opened("c1") : At(status, 1, 1);

        Assert.Equal(EnumCodes.ParseCode<CaseStatus>(expected), c.Accept(c.Next(analysis)).Status);
    }

    [Theory]
    [InlineData(new[] { 8 }, ScreeningAssessment.NotEvaluated, CaseStatus.Open)]
    [InlineData(new int[0], ScreeningAssessment.NoHit, CaseStatus.Closed)]
    public void An_unread_candidate_row_leaves_the_analysis_incomplete(int[] unread, ScreeningAssessment result, CaseStatus status)
    {
        var analysis = new CaseAnalysis([Validated()], [], [], UnreadCandidateRows: unread);

        Assert.Equal((result, status == CaseStatus.Closed, status), (analysis.CaseResult(), analysis.IsComplete(), After(analysis).Status));
    }

    [Theory]
    [InlineData(new[] { "PINNED" }, 0, CaseStatus.Closed)]
    [InlineData(new[] { "PINNED", "DOCUMENT_NOT_READ" }, 1, CaseStatus.InReview)]
    [InlineData(new[] { "DOCUMENT_NOT_SETTLED" }, 1, CaseStatus.InReview)]
    [InlineData(new[] { null, "DOCUMENT_NOT_READ", "PINNED" }, 2, CaseStatus.InReview)]
    public void A_named_document_that_was_not_read_keeps_the_case_from_closing(string?[] uses, int notRead, CaseStatus status)
    {
        var documents = uses.Select((use, i) => new RequestedDocument(DocumentId.Of($"https://news.example.test/{i}"), null, use is null ? null : EnumCodes.ParseCode<DocumentOutcome>(use))).ToList();
        var analysis = new CaseAnalysis([Validated()], [], [], RequestedDocuments: documents);

        Assert.Equal(notRead, RequestedDocuments.NotRead(documents));
        Assert.Equal((ScreeningAssessment.NoHit, status), (analysis.CaseResult(), After(analysis).Status));
    }

    [Theory]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.CategoryMapping, StageVote.ReaderNoAnswer, true)]
    [InlineData(ConditionStatus.Hit, ConditionBasis.Flag, StageVote.ReaderNoAnswer, true)]
    [InlineData(ConditionStatus.NotHit, ConditionBasis.CategoryMapping, StageVote.ReaderNoAnswer, false)]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.DocumentReading, StageVote.ReaderNoAnswer, false)]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.CategoryMapping, SourceConditions.UnmappedCategory, false)]
    public void A_missing_stage_answer_is_one_on_a_condition_that_is_not_a_document_reading(ConditionStatus status, ConditionBasis basis, string code, bool missing)
    {
        static SourceCondition Condition(ConditionStatus status, ConditionBasis basis, string code) =>
            new(ListType.AdverseMedia, status, basis, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, [code]);
        var answered = Condition(ConditionStatus.Hit, ConditionBasis.CategoryMapping, SourceConditions.UnmappedCategory);
        var alert = Pair(ScreeningAssessment.Review) with { Conditions = [answered, Condition(status, basis, code)] };

        Assert.Equal(missing, new CaseAnalysis([Validated(), alert], [], []).StageAnswerMissing());
    }
}
