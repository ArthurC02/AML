using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseLifecycle))]
public sealed class CaseLifecycleTests
{
    [Theory]
    [InlineData(ScreeningAssessment.Hit, 2, 4)]
    [InlineData(ScreeningAssessment.Review, 2, 4)]
    [InlineData(ScreeningAssessment.NoHit, 2, 4)]
    [InlineData(ScreeningAssessment.NoHit, null, 4)]
    [InlineData(ScreeningAssessment.NotApplicable, 2, 4)]
    [InlineData(ScreeningAssessment.NotEvaluated, 2, 2)]
    [InlineData(ScreeningAssessment.NotEvaluated, null, null)]
    public void Only_a_complete_revision_can_become_effective(ScreeningAssessment caseResult, int? current, int? expected) =>
        Assert.Equal(expected, CaseLifecycle.EffectiveRevision(caseResult, 4, current));

    // One pair each: its result and the identity's hard conflict and reason codes (first: the deciding one).
    private static HitResult Pair(ScreeningAssessment result, string? hardConflict = null, params string[] reasons) =>
        new(new SourceProfile(ProfileKey.Of("DJ:1"), null, ["王大明"], [], [], [], [], [], [], [], null, [], []), 1, [],
            new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), hardConflict, null,
                result == ScreeningAssessment.NoHit ? IdentityDecision.NoMatch : IdentityDecision.Review, reasons),
            result, null, [], Leaning.None, new DispositionRecommendation(null, [], []));

    private static HitResult Validated() => Pair(ScreeningAssessment.NoHit, ReasonCodes.GenderConflict, ReasonCodes.GenderConflict);

    // The status after an analysis (pipeline-api-and-batch.md#case-lifecycle): IN_REVIEW with a REVIEW or HIT pair; CLOSED
    // when there is none and every NO_HIT rests on a validated hard conflict or the match weight's guarded NO_MATCH
    // (FS_WEIGHT_NO_MATCH as the deciding, first, code); an incomplete revision (NOT_EVALUATED) leaves the status as it was.
    [Theory]
    [InlineData("no hits", "OPEN", "CLOSED")]
    [InlineData("all not applicable", "OPEN", "CLOSED")]
    [InlineData("review", "OPEN", "IN_REVIEW")]
    [InlineData("hit", "CLOSED", "IN_REVIEW")]
    [InlineData("validated no hit", "IN_REVIEW", "CLOSED")]
    [InlineData("match weight no hit", "OPEN", "CLOSED")]
    [InlineData("validated beside unvalidated", "OPEN", "IN_REVIEW")]
    [InlineData("match weight not first", "OPEN", "IN_REVIEW")]
    [InlineData("not evaluated", "CLOSED", "CLOSED")]
    [InlineData("not evaluated", "IN_REVIEW", "IN_REVIEW")]
    [InlineData("not evaluated", "OPEN", "OPEN")]
    public void The_status_after_an_analysis(string scenario, string current, string expected)
    {
        HitResult[] hits = scenario switch
        {
            "no hits" => [],
            "all not applicable" => [Pair(ScreeningAssessment.NotApplicable), Pair(ScreeningAssessment.NotApplicable)],
            "review" => [Validated(), Pair(ScreeningAssessment.Review)],
            "hit" => [Pair(ScreeningAssessment.Hit)],
            "validated no hit" => [Validated(), Pair(ScreeningAssessment.NotApplicable)],
            "match weight no hit" => [Pair(ScreeningAssessment.NoHit, null, ReasonCodes.FsWeightNoMatch)],
            "validated beside unvalidated" => [Validated(), Pair(ScreeningAssessment.NoHit, null, ReasonCodes.NonPersonSubjectReview)],
            "match weight not first" => [Pair(ScreeningAssessment.NoHit, null, ReasonCodes.NonPersonSubjectReview, ReasonCodes.FsWeightNoMatch)],
            _ => [Validated()],
        };
        var analysis = new CaseAnalysis(hits, scenario == "not evaluated" ? [ProfileKey.Of("DJ:9")] : [], []);

        Assert.Equal(EnumCodes.ParseCode<CaseStatus>(expected), CaseLifecycle.AfterAnalysis(analysis, EnumCodes.ParseCode<CaseStatus>(current)));
    }

    // A candidate row that could not be read leaves the analysis incomplete, as a missing Profile file does, whatever the
    // rows beside it gave; the current status and the effective revision stay (case-and-explanation.md#revisions).
    [Theory]
    [InlineData(new[] { 8 }, ScreeningAssessment.NotEvaluated, CaseStatus.Open, 2)]
    [InlineData(new int[0], ScreeningAssessment.NoHit, CaseStatus.Closed, 4)]
    [InlineData(null, ScreeningAssessment.NoHit, CaseStatus.Closed, 4)]
    public void An_unread_candidate_row_leaves_the_analysis_incomplete(int[]? unread, ScreeningAssessment result, CaseStatus status, int effective)
    {
        var analysis = new CaseAnalysis([Validated()], [], [], UnreadCandidateRows: unread);

        Assert.Equal((result, status), (CaseLifecycle.Aggregate(analysis), CaseLifecycle.AfterAnalysis(analysis, CaseStatus.Open)));
        Assert.Equal(effective, CaseLifecycle.EffectiveRevision(result, 4, current: 2));
    }

    // A page the Case named by URL and did not get keeps it from closing; the result and the revision stay as they are
    // (case-and-explanation.md#case-states). Null: still being read.
    [Theory]
    [InlineData(new[] { "PINNED" }, 0, CaseStatus.Closed)]
    [InlineData(new[] { "PINNED", "PAGE_NOT_READ" }, 1, CaseStatus.InReview)]
    [InlineData(new[] { "PAGE_NOT_SETTLED" }, 1, CaseStatus.InReview)]
    [InlineData(new[] { null, "PAGE_NOT_READ", "PINNED" }, 2, CaseStatus.InReview)]
    [InlineData(new string[0], 0, CaseStatus.Closed)]
    public void A_named_page_that_was_not_read_keeps_the_case_from_closing(string?[] uses, int notRead, CaseStatus status)
    {
        var pages = uses.Select((use, i) => new RequestedPage(PageId.Of($"https://news.example.test/{i}"), null, use is null ? null : EnumCodes.ParseCode<PageOutcome>(use))).ToList();
        var analysis = new CaseAnalysis([Validated()], [], [], RequestedPages: pages);

        Assert.Equal(notRead, RequestedPages.NotRead(pages));
        Assert.Equal((ScreeningAssessment.NoHit, status), (CaseLifecycle.Aggregate(analysis), CaseLifecycle.AfterAnalysis(analysis, CaseStatus.Open)));
    }

    // A batch job retries for a stage model's missing answer on a condition it could still change, one hit and one condition
    // being enough; not for a NOT_HIT nor for a pinned page's stored reading (pipeline-api-and-batch.md#durable-batch-execution).
    [Theory]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.CategoryMapping, StageVote.ReaderNoAnswer, true)]
    [InlineData(ConditionStatus.Hit, ConditionBasis.Flag, StageVote.ReaderNoAnswer, true)]
    [InlineData(ConditionStatus.NotHit, ConditionBasis.CategoryMapping, StageVote.ReaderNoAnswer, false)]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.PageReading, StageVote.ReaderNoAnswer, false)]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.CategoryMapping, SourceConditions.UnmappedCategory, false)]
    public void A_missing_stage_answer_is_one_on_a_condition_that_is_not_a_page_reading(ConditionStatus status, ConditionBasis basis, string code, bool missing)
    {
        static SourceCondition Condition(ConditionStatus status, ConditionBasis basis, string code) =>
            new(ListType.AdverseMedia, status, basis, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, [code]);
        var answered = Condition(ConditionStatus.Hit, ConditionBasis.CategoryMapping, SourceConditions.UnmappedCategory);
        var hit = Pair(ScreeningAssessment.Review) with { Conditions = [answered, Condition(status, basis, code)] };

        Assert.Equal(missing, CaseLifecycle.StageAnswerMissing(new CaseAnalysis([Validated(), hit], [], [])));
    }
}
