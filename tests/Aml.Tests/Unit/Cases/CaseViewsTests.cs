using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseViews))]
public class CaseViewsTests
{
    [Fact]
    public void Without_an_effective_revision_the_result_is_null_and_the_latest_revision_is_linked()
    {
        var partial = CaseViews.Summary(CaseRevisions.After(CaseRevisions.Incomplete, CaseRevisions.Incomplete), null);
        Assert.Null(partial.Result);
        Assert.Null(partial.Alerts);
        Assert.Equal("/api/v1/cases/c1/revisions/2", partial.Revision);
        Assert.Contains("revision 2 未完成", partial.Conclusion, StringComparison.Ordinal);

        var never = CaseViews.Summary(CaseRevisions.Opened("c1"), null);
        Assert.Null(never.Revision);
        Assert.Equal("尚未分析", never.Conclusion);
    }
}
