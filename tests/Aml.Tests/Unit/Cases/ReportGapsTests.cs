using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.Report;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using static Aml.Tests.Unit.Cases.ReportedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport), typeof(ExplanationBuilder))]
public class ReportGapsTests
{
    private static readonly IReadOnlyList<RequestedDocument> Requested = [new(DocumentId.Of("https://news.example.test/1"), DocumentStatus.Read, DocumentOutcome.Pinned),
        new(DocumentId.Of("https://news.example.test/2"), DocumentStatus.Refused, DocumentOutcome.DocumentNotRead), new(DocumentId.Of("https://news.example.test/3"), DocumentStatus.Pending)];

    [Fact]
    public void The_report_and_the_explanation_say_what_was_not_read()
    {
        var documents = Requested;
        var revision = PairRevision();
        var about = About(revision with { Result = revision.Result with { RequestedDocuments = documents, UnreadCandidateRows = [8, 11] } });
        Assert.Equal(("8；11", 2), (about["無法讀取的疑似名單列（案件資訊行號）"], about["案件網址中未讀入的網頁數"]));
        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個；案件網址 3 頁中有 2 頁未讀入", about["結論"]);
        var read = About(revision with { Result = revision.Result with { RequestedDocuments = [documents[0]] } });
        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個", read["結論"]);
        Assert.DoesNotContain(read.Keys, k => k is "無法讀取的疑似名單列（案件資訊行號）" or "案件網址中未讀入的網頁數");

        int? Explained(IReadOnlyList<RequestedDocument>? named) => ExplanationBuilder.Build(EmptyInput, new CaseAnalysis([], [], [], RequestedDocuments: named)).RequestedDocumentsNotRead;
        Assert.Equal((2, null, null), (Explained(documents), Explained([documents[0]]), Explained(null)));
    }

    [Theory]
    [InlineData(2, "網頁搜尋不完整，不得視為查無相關網頁（保留的網頁中有 2 頁未讀取）")]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void A_search_s_unread_documents_are_said_in_the_conclusion_the_explanation_and_the_report(int? notRead, string? said)
    {
        var search = notRead is { } n ? new LatestSearch(new SearchId("s-1"), n) : null;
        var revision = PairRevision();
        var about = About(revision with { Result = revision.Result with { LatestSearch = search } });

        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個" + (said is null ? "" : $"；{said}"), about["結論"]);
        Assert.Equal((said, said is not null), (about.GetValueOrDefault("網頁搜尋"), about.ContainsKey("網頁搜尋")));
        Assert.Equal(said, ExplanationBuilder.Build(EmptyInput, new CaseAnalysis([], [], [], LatestSearch: search)).WebSearch);
    }

    [Fact]
    public void The_report_names_the_judgment_lookup_it_speaks_of()
    {
        var revision = PairRevision();
        IReadOnlyList<object?> Named(JudgmentLookup? lookup) =>
            [.. CaseReport.Of(Record(CaseStatus.InReview), revision with { Result = revision.Result with { JudgmentLookup = lookup } }, ReportView.Summary).Tables[0].Rows.Where(r => (string?)r[1] == "裁判書查詢編號").Select(r => r[2])];

        Assert.Equal(["l-1（此 revision 所載的查詢；之後的查詢若結果相同，不另寫 revision，最近一次見案件摘要的 judgmentLookup）"],
            Named(JudgmentLookup.NotAsked(new LookupId("l-1"), JudgmentLookupGap.NameNotSent)));
        Assert.Empty(Named(null));
    }
}
