using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using static Aml.Tests.Unit.Cases.ReportedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseViews), typeof(ExplanationBuilder))]
public class NotCheckedTests
{
    private const string Reviewed = "案件結果 待審核（REVIEW，revision 1）：1 個警示，待審核 1 個";

    private static readonly IReadOnlyList<RequestedDocument> Requested = [new(DocumentId.Of("https://news.example.test/1"), DocumentStatus.Read, DocumentOutcome.Pinned),
        new(DocumentId.Of("https://news.example.test/2"), DocumentStatus.Refused, DocumentOutcome.DocumentNotRead), new(DocumentId.Of("https://news.example.test/3"), DocumentStatus.Pending)];

    private static readonly AnalysisRecord Stored = PairRevision();

    private static string Conclusion(Func<CaseAnalysis, CaseAnalysis> after) => CaseViews.Summary(Record(), Stored with { Result = after(Stored.Result) }).Conclusion;

    private static CaseExplanation Explained(CaseAnalysis analysis) => ExplanationBuilder.Build(ReviewedCase.Input(ReviewedCase.Customer()), analysis);

    [Fact]
    public void The_conclusion_and_the_explanation_say_what_was_not_read()
    {
        Assert.Equal("案件結果 待審核（NOT_EVALUATED，revision 1）：1 個警示，待審核 1 個；案件網址 3 頁中有 2 頁未讀入", Conclusion(a => a with { RequestedDocuments = Requested, UnreadCandidateRows = [8, 11] }));
        Assert.Equal(Reviewed, Conclusion(a => a with { RequestedDocuments = [Requested[0]] }));

        int? NotRead(IReadOnlyList<RequestedDocument>? named) => Explained(new([], [], [], RequestedDocuments: named)).RequestedDocumentsNotRead;
        Assert.Equal((2, null, null), (NotRead(Requested), NotRead([Requested[0]]), NotRead(null)));
    }

    [Theory]
    [InlineData(2, "網頁搜尋不完整，不得視為查無相關網頁（保留的網頁中有 2 頁未讀取）")]
    [InlineData(0, null)]
    [InlineData(null, null)]
    [InlineData(0, "網頁搜尋不完整，不得視為查無相關網頁（搜尋服務未回應）", SearchQueryOutcome.ProviderNotAnswering)]
    [InlineData(2, "網頁搜尋不完整，不得視為查無相關網頁（搜尋服務拒絕此查詢、公開資料平台未回應、保留的網頁中有 2 頁未讀取）", SearchQueryOutcome.ProviderRefused, SearchQueryOutcome.PlatformNotAnswering)]
    public void What_a_search_did_not_ask_or_read_is_said_in_the_conclusion_and_the_explanation(int? notRead, string? said, params SearchQueryOutcome[] notAsked)
    {
        var search = notRead is { } n ? new LatestSearch(new SearchId("s-1"), n, notAsked) : null;

        Assert.Equal(Reviewed + (said is null ? "" : $"；{said}"), Conclusion(a => a with { LatestSearch = search }));
        Assert.Equal(said, Explained(new([], [], [], LatestSearch: search)).WebSearch);
    }
}
