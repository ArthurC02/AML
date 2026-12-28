using Aml.Core.Cases;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.Search;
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

    [Theory]
    [InlineData(ProgressState.Running, "c1（案件仍在處理中，結果尚非最終）")]
    [InlineData(ProgressState.Finished, "c1")]
    public void The_case_number_says_when_the_case_is_still_being_processed(ProgressState state, string number) =>
        Assert.Equal(number, CaseReport.Of(After(Complete), PairRevision(), new CaseProgress(state, CaseStep.SearchWeb, T0)).CaseNumber);

    private static AnalysisRecord Reviewed(LatestSearch? search = null) => PairRevision() is var pair ? pair with { Result = pair.Result with { LatestSearch = search } } : null!;

    private static CaseProgress Finished(CaseSource source, string reason) => new(ProgressState.Finished, CaseStep.LeftToReviewer, T0, [new(source, reason)]);

    private static (string Used, string Left) Said(CaseRecord caseRecord, AnalysisRecord revision, CaseProgress? progress) =>
        CaseReport.Of(caseRecord, revision, progress).Overall is var overall ? (overall.Said("P39")!, overall.Said("P42")!) : default;

    [Theory]
    [InlineData(CaseSource.Judgments, "SOURCE_NOT_CONFIGURED", "裁判書未查完（未設定此來源）")]
    [InlineData(CaseSource.WebSearch, "EARLIER_SOURCE_FAILED", "網路搜尋未查完（前一個來源的工作失敗）")]
    [InlineData(CaseSource.WebSearch, "EXCEPTION:PlatformRequestRejectedException", "網路搜尋未查完（未預期的例外）")]
    [InlineData(CaseSource.Judgments, "PLATFORM_UNAVAILABLE", "裁判書未查完（公開資料平台無法使用）")]
    [InlineData(CaseSource.AdverseNews, "LEASE_EXPIRED", "負面新聞未查完（租約逾期）")]
    public void A_source_only_the_progress_calls_not_checked_is_said_with_its_reason(CaseSource source, string reason, string said)
    {
        var plain = Said(Record(), Reviewed(), null);

        Assert.Equal((plain.Used + said + "，不得視為查無資料。", plain.Left + said + "，由人員另行查核。"), Said(Record(), Reviewed(), Finished(source, reason)));
    }

    [Fact]
    public void What_the_revision_itself_says_was_not_checked_is_not_said_twice()
    {
        var revision = Reviewed(new LatestSearch(new("s"), 0, [SearchQueryOutcome.ProviderNotAnswering]));

        Assert.Equal(Said(Record(), revision, null), Said(Record(), revision, Finished(CaseSource.WebSearch, "PROVIDER_NOT_ANSWERING")));
    }

    [Fact]
    public void A_report_with_every_source_checked_or_of_an_older_revision_is_the_same_as_without_the_progress()
    {
        static IEnumerable<string?> Cells(CaseReport report) =>
            [report.CaseNumber, .. report.Candidates.SelectMany(page => page.Blocks).Append(report.Overall).SelectMany(block => block.Answers).Select(answer => answer.Answer)];
        var later = After(Complete, Complete);

        Assert.Equal(Cells(CaseReport.Of(Record(), PairRevision())), Cells(CaseReport.Of(Record(), PairRevision(), new CaseProgress(ProgressState.Finished, CaseStep.Decided, T0))));
        Assert.Equal(Cells(CaseReport.Of(later, PairRevision())), Cells(CaseReport.Of(later, PairRevision(), Finished(CaseSource.WebSearch, "SOURCE_NOT_CONFIGURED"))));
    }

    [Fact]
    public void The_report_is_stamped_with_the_time_of_its_revision() =>
        Assert.Equal(T0.AddMinutes(5), CaseReport.Of(Record(), PairRevision() with { CreatedAt = T0.AddMinutes(5) }).Stamp);
}
