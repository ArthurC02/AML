using Aml.Core.Cases;
using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

/// <summary>Case and hit summaries without an effective revision.</summary>
[Unit(typeof(CaseViews))]
public class CaseViewsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    private static CaseRecord Case(int current, int? effective) => new(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, current, effective, T0, T0);

    [Fact]
    public void Without_an_effective_revision_the_result_is_null_and_the_latest_revision_is_linked()
    {
        var partial = CaseViews.Summary(Case(2, null), null);
        Assert.Null(partial.Result);
        Assert.Null(partial.Hits);
        Assert.Equal("/api/v1/cases/c1/revisions/2", partial.Revision);
        Assert.Contains("revision 2 未完成", partial.Conclusion, StringComparison.Ordinal);

        var never = CaseViews.Summary(Case(0, null), null);
        Assert.Null(never.Revision);
        Assert.Equal("尚未分析", never.Conclusion);
    }
}
