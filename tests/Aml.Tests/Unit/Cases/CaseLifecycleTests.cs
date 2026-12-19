using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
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
            result, null, [], false, new DispositionRecommendation(null, [], []));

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
}
