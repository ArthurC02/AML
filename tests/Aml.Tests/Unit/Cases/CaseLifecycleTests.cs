using Aml.Core.Assessment;
using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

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
}
