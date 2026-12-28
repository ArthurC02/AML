using Aml.Core.Cases;
using Aml.Core.Cases.Report;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class ReviewSourceAnswersTests
{
    private const string Url = "https://news.example.test/a/1", Indicted = "臺北地檢署依詐欺罪起訴張文華";
    private const string Unjudged = "系統未評定其可信度，由審查人員確認。", First = "C｜引用來源 1　P17–P22（含 AI 新增引用）", Second = "C｜引用來源 2　P17–P22（含 AI 新增引用）";
    private const string NotRead = "未讀入原文，本報告沒有引用其內文。", ListedOnly = "名單列為名單人物「張文華」的資料來源；未讀入原文，未能確認原文是否提到此人。";

    private static SourceReference Listed(string? url) => new("DJ:1#source-1", "某報", url, null, null);

    private static CaseInput Asked(DocumentStatus status, DocumentOutcome? use) => Input([Listed(Url)]) with { RequestedDocuments = [new(DocumentId.Of(Url), status, use)] };

    [Fact]
    public void An_attached_article_is_traced_quoted_and_related_to_the_person()
    {
        Assert.Equal(
        [
            "[S1] 某報「投資詐欺案」",
            "原始出處：某報。未附網址；可由附於案件的原文追溯（來源編號 N1）。",
            $"「{Indicted}」",
            "原文載有名單人物姓名「張文華」（出現 1 次），並載有此人的案件事件。",
            "媒體或其他網站：某報。" + Unjudged,
            "網址：未附；原文全文附於案件資料，已讀入；未另行開啟網頁；引用 1 句，均照錄讀入的原文。",
        ], Answers(Report(Article(Indicted + "。")), First).Values);
    }

    [Fact]
    public void A_page_opened_from_the_list_s_url_is_named_by_the_list_and_the_list_s_own_source_points_at_it()
    {
        var page = NamedOnDocument.Document(Indicted + "。") with { DocumentId = DocumentId.Of(Url), Url = Url };
        var report = Report(Asked(DocumentStatus.Read, DocumentOutcome.Pinned) with { Documents = [page] });

        Assert.Equal(
        [
            "[S1] 某報", "原始出處：某報。可追溯：有網址，且已讀入原文。", "原文與引用句見 [S2]。", "原文載有名單人物姓名「張文華」（出現 1 次），並載有此人的案件事件。",
            "媒體或其他網站：某報。" + Unjudged, $"網址：{Url}；原文已讀入，見 [S2]；引用 1 句，均照錄讀入的原文。",
        ], Answers(report, First).Values);
        Assert.Equal(
        [
            "[S2] 某報（news.example.test）「詐欺案起訴」", "原始出處：某報（news.example.test）。可追溯：有網址，且已讀入原文。", $"「{Indicted}」",
            "原文載有名單人物姓名「張文華」（出現 1 次），並載有此人的案件事件。", "媒體或其他網站：某報（news.example.test）。" + Unjudged,
            $"網址：{Url}；已開啟並讀入原文（取得日期 2026-11-20）；引用 1 句，均照錄讀入的原文。",
        ], Answers(report, Second).Values);
        Assert.Equal("某報（news.example.test）", Answers(report, "B｜")["P10"]);
    }

    [Theory]
    [InlineData(DocumentStatus.Refused, DocumentOutcome.DocumentNotRead, "系統未能取得網頁內容，請自行開啟網址查看")]
    [InlineData(DocumentStatus.Failed, DocumentOutcome.DocumentNotRead, "系統未能取得網頁內容，請自行開啟網址查看")]
    [InlineData(DocumentStatus.Pending, DocumentOutcome.DocumentNotSettled, "未能開啟或讀入（等待逾時，網頁未讀完）")]
    [InlineData(DocumentStatus.Pending, null, "網頁仍在讀取，本報告產生時尚未讀入")]
    public void A_page_not_read_quotes_nothing_and_says_why(DocumentStatus status, DocumentOutcome? use, string said)
    {
        var report = Report(Asked(status, use));

        Assert.Equal(["[S1] 某報", "原始出處：某報。有網址可追溯，但本報告未讀入原文。", NotRead, ListedOnly, "媒體或其他網站：某報。" + Unjudged, $"網址：{Url}；{said}；沒有引用句。"], Answers(report, First).Values);
        Assert.DoesNotContain(report.Candidates[0].Blocks, b => b.ScoreGroup == "1B");
    }

    [Theory]
    [InlineData(null, "無法追溯：未附可用的網址，也未附原文。", "網址：未附；沒有可開啟的網頁；沒有引用句。")]
    [InlineData("news", "無法追溯：未附可用的網址，也未附原文。", "網址：news；所附網址不完整或無法辨識，未開啟；沒有引用句。")]
    [InlineData("https://global.factiva.com/redir?an=1", "有網址可追溯，但本報告未讀入原文。", "網址：https://global.factiva.com/redir?an=1；網址須登入才能開啟，未讀取；沒有引用句。")]
    [InlineData(Url, "有網址可追溯，但本報告未讀入原文。", $"網址：{Url}；本案未開啟此網址；沒有引用句。")]
    public void A_source_without_an_article_says_what_can_be_traced(string? url, string trace, string address)
    {
        var answers = Answers(Report(Input([Listed(url)])), First);

        Assert.Equal(("原始出處：某報。" + trace, NotRead, ListedOnly, address), (answers["P18"], answers["P19"], answers["P20"], answers["P22"]));
    }

    [Theory]
    [InlineData("https://www.moj.gov.tw/1", "法務部", "政府或法院的網站（www.moj.gov.tw）。")]
    [InlineData(null, "臺灣臺北地方檢察署", "政府或法院（依所載發布單位：臺灣臺北地方檢察署）。")]
    [InlineData("https://gov.tw.example.test/1", "法務部", "媒體或其他網站：法務部。" + Unjudged)]
    public void Only_a_government_host_or_publisher_is_called_official(string? url, string name, string said) =>
        Assert.Equal(said, Answers(Report(Input([Listed(url) with { Name = name }])), First)["P21"]);

    [Fact]
    public void A_court_judgment_is_named_by_its_number_and_is_the_court_s()
    {
        var read = DocumentLookups.Judgment($"臺北地方法院判處被告{Name}有期徒刑一年。");
        var judgment = read with { Persons = [.. read.Persons!.Select((p, i) => p with { ProfileKey = ProfileKey.DocumentPerson(read.DocumentId, i + 1, read.JudgmentId) })] };
        var report = Report(NamedOnDocument.Input(judgment, NamedOnDocument.Subject(Name)));

        var answers = Answers(report, First);
        Assert.Equal(("[S1] 司法院裁判書系統，裁判書編號 JY:TPDM,115,金訴,1,20260615,1", "政府或法院：司法院公開的裁判書。", "司法院裁判書系統"), (answers["P17"], answers["P21"], Answers(report, "B｜")["P10"]));
        Assert.Equal("名單人物張文華：臺北地方法院判決有罪（有期徒刑一年）[S1]。", Answers(report, "B｜")["P12"]);
    }

    [Fact]
    public void The_list_s_notes_are_quoted_as_the_provider_s_words()
    {
        var input = Input([]);
        var notes = new ProfileNotes("Indicted for fraud.", "名單資料_1.txt:9", []);
        var report = Report(input with { Profiles = input.Profiles.ToDictionary(p => p.Key, p => p.Value with { Notes = notes }) });

        Assert.Equal(
        [
            "[S1] 名單供應商的名單附註（Watchlist ProfileNotes）", "原始出處：名單供應商的名單附註（Watchlist ProfileNotes）。可追溯：名單 DJ:1 的附註。", "「Indicted for fraud.」",
            "名單供應商為名單人物「張文華」（DJ:1）所寫的附註。", "名單供應商自行撰寫的內容，不是原始文件。", "網址：未附；名單附註，隨名單資料提供；引用 1 句，均照錄讀入的原文。",
        ], Answers(report, First).Values);
    }
}
