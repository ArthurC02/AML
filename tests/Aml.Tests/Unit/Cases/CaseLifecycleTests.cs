using Aml.Core.Cases;

namespace Aml.Tests.Unit.Cases;

public sealed class CaseLifecycleTests
{
    [Theory]
    [InlineData(ExecutionStatus.Completed, 2, 4)]
    [InlineData(ExecutionStatus.Completed, null, 4)]
    [InlineData(ExecutionStatus.Pending, 2, 2)]
    [InlineData(ExecutionStatus.Pending, null, null)]
    [InlineData(ExecutionStatus.Running, 2, 2)]
    [InlineData(ExecutionStatus.Running, null, null)]
    [InlineData(ExecutionStatus.Partial, 2, 2)]
    [InlineData(ExecutionStatus.Partial, null, null)]
    [InlineData(ExecutionStatus.Failed, 2, 2)]
    [InlineData(ExecutionStatus.Failed, null, null)]
    public void Only_a_completed_revision_can_become_effective(ExecutionStatus execution, int? current, int? expected) =>
        Assert.Equal(expected, CaseLifecycle.EffectiveRevision(execution, 4, current));
}
