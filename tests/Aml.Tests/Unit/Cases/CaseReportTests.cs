using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using static Aml.Tests.CaseRevisions;
using static Aml.Tests.Unit.Cases.ReportedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class CaseReportTests
{
    [Fact]
    public void The_case_number_says_when_the_revision_is_not_the_effective_one()
    {
        static string FirstOf(CaseRecord caseRecord) => CaseReport.Of(caseRecord, PairRevision()).CaseNumber;

        Assert.Equal("c1", FirstOf(After(Complete)));
        Assert.Equal("c1（revision 1，不是生效 revision；生效 revision 為 2）", FirstOf(After(Complete, Complete)));
        Assert.Equal("c1（revision 1，不是生效 revision；尚無生效 revision）", FirstOf(After(Incomplete)));
    }

    [Fact]
    public void The_report_is_stamped_with_the_time_of_its_revision() =>
        Assert.Equal(T0.AddMinutes(5), CaseReport.Of(Record(), PairRevision() with { CreatedAt = T0.AddMinutes(5) }).Stamp);
}
