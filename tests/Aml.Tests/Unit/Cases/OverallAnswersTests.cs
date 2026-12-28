using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.Report;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ReviewedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class OverallAnswersTests
{
    private const string Undecided = "無法確定是否為同一人（沒有姓名、國籍、性別以外的佐證、雙方沒有共同直接識別資料）；名單條件：負面新聞成立。";

    private static CaseInput FourCandidates() =>
        Input(Customer(Passport), Listed(1) with { Identifications = [Passport] }, Listed(2, new PartialDate(1970, 3, 5)), Listed(3), Listed(4));

    [Fact]
    public void The_whole_Case_names_its_candidates_by_page_where_they_differ()
    {
        RequestedDocument[] pages = [new(DocumentId.Of("https://news.example.test/2"), DocumentStatus.Refused, DocumentOutcome.DocumentNotRead)];
        var overall = Report(FourCandidates(), a => a with { RequestedDocuments = pages, JudgmentLookup = JudgmentLookup.Of(new("l-1"), null, [LookupIncompleteness.JudgmentsNotCollected]) }).Overall;

        Assert.Equal(("F｜全案總結 P37–P42", "4"), (overall.Title, overall.ScoreGroup));
        Assert.Equal<(string, string, string?)>(
        [
            ("P37", "整案判定", "符合：疑似名單共 4 筆，符合 1 筆、待審核 2 筆、不符合 1 筆。"),
            ("P38", "內部資料說明", "本行客戶資料：中文姓名、國籍／所在地國家、年齡、性別、證件號碼／統編；名單記錄：疑似名單 1（DJ:1）、疑似名單 2（DJ:2）、疑似名單 3（DJ:3）、疑似名單 4（DJ:4）。"),
            ("P39", "外部資料說明", "沒有附加新聞，已讀入的網頁中也沒有疑似名單的新聞；案件網址 1 頁中有 1 頁未讀入；裁判書查詢不完整，不得視為查無裁判書（裁判書尚未收集）。"),
            ("P40", "內外部資料一致及差異", "有支持是同一人的佐證：疑似名單 1（證件）；有指向不是同一人的證據：疑似名單 2（出生日期）；沒有佐證也沒有不一致的證據：疑似名單 3、4。"),
            ("P41", "關鍵依據或資料不足／矛盾", "疑似名單 1：是同一人（證件直接相符）；名單條件：負面新聞成立。疑似名單 2：不是同一人（完整出生日期相差逾兩年）；名單條件：負面新聞成立。疑似名單 3、4：" + Undecided),
            ("P42", "最後結論", "整案結果為「符合」。疑似名單 1 符合，由人員決定處置。疑似名單 3、4 由人員判斷是否為同一對象。待查核（尚未執行）：地區關聯、判決當事人身分。"
                + "案件網址 1 頁中有 1 頁未讀入，由人員自行查看。裁判書查詢不完整，由人員另行查核。"),
        ], overall.Answers.Select(answer => (answer.Number, answer.Item, answer.Answer)));
    }

    [Fact]
    public void A_Case_without_candidates_answers_every_question() => Assert.Equal(
        ["不符合：沒有疑似名單。", "沒有疑似名單，沒有進行客戶與名單的比對。", "未使用外部資料：沒有附加新聞，也沒有讀取網頁、查詢裁判書或搜尋網頁。",
            "沒有疑似名單，沒有進行客戶與名單的比對。", "沒有疑似名單。", "整案結果為「不符合」。沒有須由人員覆核的疑似名單，處置仍由人員確認。"],
        Report(Input(Customer())).Overall.Answers.Select(answer => answer.Answer));

    [Fact]
    public void Without_candidates_a_page_still_unread_is_said_beside_the_absence() => Assert.Equal(
        ["不符合：已讀入的資料中沒有疑似名單（案件網址 1 頁中有 1 頁未讀入）。", "已讀入的資料中沒有疑似名單（案件網址 1 頁中有 1 頁未讀入），沒有進行客戶與名單的比對。",
            "沒有附加新聞，已讀入的網頁中也沒有疑似名單的新聞；案件網址 1 頁中有 1 頁未讀入。", "已讀入的資料中沒有疑似名單（案件網址 1 頁中有 1 頁未讀入），沒有進行客戶與名單的比對。",
            "已讀入的資料中沒有疑似名單（案件網址 1 頁中有 1 頁未讀入）。", "整案結果為「不符合」。案件網址 1 頁中有 1 頁未讀入，由人員自行查看。"],
        Report(Input(Customer()), a => a with { RequestedDocuments = [new(DocumentId.Of("https://news.example.test/2"), DocumentStatus.Pending)] }).Overall.Answers.Select(answer => answer.Answer));

    [Fact]
    public void An_incomplete_analysis_says_what_is_missing()
    {
        var overall = Report(Input(Customer(), Listed(1)), a => a with { NotEvaluatedProfiles = [ProfileKey.Of("DJ:9")], UnreadCandidateRows = [8, 11] }).Overall;

        Assert.Equal("待審核（分析不完整）：疑似名單共 1 筆，待審核 1 筆；名單 DJ:9 無法評估；案件資訊第 8、11 行的疑似名單無法讀取。", overall.Said("P37"));
        Assert.Equal($"疑似名單 1：{Undecided}名單 DJ:9 無法評估。案件資訊第 8、11 行的疑似名單無法讀取。", overall.Said("P41"));
        Assert.Equal("整案結果為「待審核」。疑似名單 1 由人員判斷是否為同一對象。待查核（尚未執行）：地區關聯、判決當事人身分。"
            + "分析不完整（名單 DJ:9 無法評估、案件資訊第 8、11 行的疑似名單無法讀取），補齊資料後須重新分析。", overall.Said("P42"));
    }

    [Fact]
    public void Leanings_are_counted_and_an_excluded_Case_leaves_nothing_to_review()
    {
        var (subject, profile) = LeaningPair.Pair("row 2");
        Assert.Equal("待審核：疑似名單共 1 筆，符合（待審核） 1 筆。", Report(ScreenedPair.Input(subject, profile)).Overall.Said("P37"));
        Assert.Equal("整案結果為「不符合」。沒有須由人員覆核的疑似名單，處置仍由人員確認。", Report(Input(Customer(), Listed(2, new PartialDate(1970, 3, 5)))).Overall.Said("P42"));
    }

    [Fact]
    public void News_and_documents_are_counted_by_page()
    {
        var news = new Core.PartiesAndLists.Profiles.NewsItem("DOC1", "詐欺案起訴", "某報", new PartialDate(2026, 3, 1), "張文華涉嫌詐欺。");
        Assert.Equal("附加新聞與依網址讀取的新聞：疑似名單 1（1 則）。", Report(ScreenedPair.Input(Customer(), Listed(1), news)).Overall.Said("P39"));

        var page = Report(NamedOnDocument.Input(NamedOnDocument.Document("臺北地檢署偵結詐欺案，被告王大明遭提起公訴。"))).Overall;
        Assert.Equal("本行客戶資料：中文姓名、國籍／所在地國家、年齡、性別；疑似名單 1 不是名單記錄，沒有本行名單資料。", page.Said("P38"));
        Assert.Equal("疑似名單 1 取自網頁；已比對 1 份網頁或裁判書所載的人物或公司。", page.Said("P39"));
    }
}
