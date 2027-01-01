using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SharedEvent), Rule = "source-admission.md#page-persons-as-candidates")]
public sealed class SharedEventTests
{
    private const string Indicted = "張文華涉嫌詐欺，2026年3月5日遭臺北地檢署提起公訴。";
    private const string Undated = "張文華日前遭臺北地檢署依詐欺罪嫌提起公訴，全案移由法院審理。";
    private const string PageUrl = "https://news.example.test/a/9";

    private static NewsItem News(string id, string text) => new(id, "詐欺案", "某報", new PartialDate(2026, 5, 20), text);

    private static CaseInput Two(string first, string second) => ReviewedCase.Input(ReviewedCase.Customer(), ReviewedCase.Listed(1), ReviewedCase.Listed(2)) with
    {
        NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [News("N1", first)], [new("2")] = [News("N2", second)] },
    };

    private static CaseExplanation Explained(CaseInput input) => ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf));

    private static string? Shared(CaseInput input) => Explained(input).SharedEvents is not { } events ? null
        : string.Join(" + ", events.Select(e => $"{e.Type} {e.Actor} {e.Date} {string.Join(',', e.Offences)}: {string.Join(' ', e.Reports.Select(r => $"{r.AlertNumber}[{r.SourceRef}]{r.SourceId}"))}"));

    [Theory]
    [InlineData("told in other words", "臺北地檢署於2026年3月5日依加重詐欺罪嫌起訴張文華。", true)]
    [InlineData("another day", "張文華涉嫌詐欺，2026年3月6日遭臺北地檢署提起公訴。", false)]
    [InlineData("the month alone", "張文華涉嫌詐欺，2026年3月遭臺北地檢署提起公訴。", false)]
    [InlineData("no date", "張文華涉嫌詐欺，遭臺北地檢署提起公訴。", false)]
    [InlineData("another charge", "張文華涉嫌販賣毒品，2026年3月5日遭臺北地檢署提起公訴。", false)]
    [InlineData("no charge", "張文華2026年3月5日遭臺北地檢署提起公訴。", false)]
    [InlineData("another event", "張文華涉嫌詐欺，2026年3月5日遭法院裁定羈押。", false)]
    [InlineData("denied", "張文華涉嫌詐欺，2026年3月5日未遭臺北地檢署提起公訴。", false)]
    [InlineData("a masked name", "張○華涉嫌詐欺，2026年3月5日遭臺北地檢署提起公訴。", false)]
    [InlineData("another prosecutors office", "張文華涉嫌詐欺，2026年3月5日遭高雄地檢署提起公訴。", false)]
    [InlineData("the charge of another in the sentence", "張文華涉嫌洗錢，2026年3月5日遭臺北地檢署提起公訴，李志明另涉詐欺。", false)]
    [InlineData("another party", "李志明涉嫌詐欺，2026年3月5日遭臺北地檢署提起公訴。張文華是被害人。", false)]
    public void Two_reports_are_one_event_where_party_type_day_and_charge_are_all_told_the_same(string second, string text, bool same) =>
        Assert.Equal((second, same ? "Indictment 張文華 2026-03-05 FRAUD: 1[S1]N1 2[S1]N2" : null), (second, Shared(Two(Indicted, text))));

    [Theory]
    [InlineData("批准", "Arrest 張文華 2026-03-05 FRAUD: 1[S1]N1 2[S1]N2")]
    [InlineData("不批准", null)]
    public void An_arrest_refused_in_two_reports_is_no_shared_arrest(string ruling, string? shared) =>
        Assert.Equal(shared, Shared(Two($"檢察院2026年3月5日以涉嫌詐欺{ruling}逮捕張文華。", $"檢察院2026年3月5日就涉嫌詐欺一案{ruling}逮捕張文華。")));

    [Theory]
    [InlineData("the sentence as it stands", Undated, true)]
    [InlineData("a page's own lines around it", "記者王小明報導 2026/05/21 14:20\n" + Undated + "延伸閱讀：更多社會新聞。", true)]
    [InlineData("another dateline", "（中央社記者王小明臺北5日電）" + Undated, true)]
    [InlineData("one word changed", "張文華昨日遭臺北地檢署依詐欺罪嫌提起公訴，全案移由法院審理。", false)]
    [InlineData("the same words of another", "李志明日前遭臺北地檢署依詐欺罪嫌提起公訴，全案移由法院審理。張文華是被害人。", false)]
    public void An_event_with_no_date_is_one_event_where_its_sentence_is_the_same(string second, string text, bool same)
    {
        var shared = Explained(Two(Undated, text)).SharedEvents;
        Assert.Equal((second, same ? (true, null, 2) : null), (second, shared is null ? null : ((bool, PartialDate?, int)?)(shared.Single().Reprinted, shared.Single().Date, shared.Single().Reports.Count)));
    }

    [Fact]
    public void A_short_sentence_or_a_judgment_is_no_reprint()
    {
        Assert.Null(Shared(Two("張文華涉嫌詐欺，遭提起公訴。", "張文華涉嫌詐欺，遭提起公訴。")));

        const string shortDated = "張文華詐欺，2026年3月5日遭起訴。";
        Assert.False(Assert.Single(Explained(Two(shortDated, shortDated)).SharedEvents!).Reprinted);
        Assert.Null(Shared(TwoJudgments(Undated)));
    }

    [Fact]
    public void Two_judgments_are_two_cases_even_on_one_day() => Assert.Null(Shared(TwoJudgments(Indicted)));

    private static CaseInput TwoJudgments(string text)
    {
        DocumentRecord Court(string number) => Page($"https://judgment.example.test/{number}", text, JudgmentId.Parse($"TPDM,115,金訴,{number},20260305,1"));
        return ReviewedCase.Input(ReviewedCase.Customer()) with { Documents = [Court("101"), Court("102")] };
    }

    [Fact]
    public void Two_reprints_and_a_report_of_the_same_day_are_one_event()
    {
        var input = ReviewedNews.Input([], News("N1", Indicted), News("N2", Indicted), News("N3", "臺北地檢署於2026年3月5日依加重詐欺罪嫌起訴張文華。"));

        Assert.Equal("Indictment 張文華 2026-03-05 FRAUD: 1[S1]N1 1[S2]N2 1[S3]N3", Shared(input));
        Assert.False(Assert.Single(Explained(input).SharedEvents!).Reprinted);
    }

    [Fact]
    public void One_article_under_two_profiles_is_one_report()
    {
        var items = new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [News("N1", Indicted)], [new("2")] = [News("N1", Indicted)] };
        Assert.Null(Shared(Two("", "") with { NewsByProfileId = items }));

        items = new() { [new("1")] = [News("N1", Indicted) with { Url = PageUrl }], [new("2")] = [News("N1", Indicted)] };
        Assert.Null(Shared(Two("", "") with { NewsByProfileId = items }));

        items = new() { [new("1")] = [News("", Indicted) with { Url = PageUrl }], [new("2")] = [News("", Indicted) with { Url = PageUrl + "#top" }] };
        Assert.Null(Shared(Two("", "") with { NewsByProfileId = items }));
    }

    [Fact]
    public void Two_names_of_the_profiles_are_two_parties()
    {
        var names = new[] { "張文華", "李志明" };
        var input = ReviewedCase.Input(ReviewedCase.Customer(), ReviewedCase.Listed(1) with { Names = names }, ReviewedCase.Listed(2) with { Names = names }) with
        {
            NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>
            {
                [new("1")] = [News("N1", Indicted), News("N3", "李志明涉嫌詐欺，2026年3月5日遭法院裁定羈押。")],
                [new("2")] = [News("N2", Indicted.Replace("張文華", "李志明", StringComparison.Ordinal))],
            },
        };

        Assert.Null(Shared(input));
    }

    [Fact]
    public void Reports_under_one_profile_are_one_event_too_and_one_report_alone_is_none()
    {
        var one = ReviewedNews.Input([], News("N1", Indicted), News("N2", Indicted));

        Assert.Equal("Indictment 張文華 2026-03-05 FRAUD: 1[S1]N1 1[S2]N2", Shared(one));
        Assert.Null(Shared(ReviewedNews.Input([], News("N1", Indicted + Indicted))));
    }

    [Theory]
    [InlineData("a page received by its URL", "1 3")]
    [InlineData("a page a search found", "1 3")]
    [InlineData("a judgment beside a page a search found", "3 2")]
    public void The_sources_stand_in_the_order_of_their_reliability(string other, string alerts)
    {
        var page = Page(PageUrl, Indicted, null);
        var judgment = JudgmentId.Parse("TPDM,115,金訴,101,20260305,1");
        var input = other switch
        {
            "a page received by its URL" => Two(Indicted, "") with { Documents = [page], NewsByProfileId = OfFirst() },
            "a page a search found" => Two(Indicted, "") with { Documents = [page], NewsByProfileId = OfFirst(), FoundPageIds = [page.DocumentId] },
            _ => ReviewedCase.Input(ReviewedCase.Customer(), ReviewedCase.Listed(1)) with { Documents = [page, Page("https://judgment.example.test/1", Indicted, judgment)], FoundPageIds = [page.DocumentId] },
        };

        Assert.Equal(alerts, string.Join(' ', Assert.Single(Explained(input).SharedEvents!).Reports.Select(r => r.AlertNumber)));
    }

    private static Dictionary<ProfileId, IReadOnlyList<NewsItem>> OfFirst() => new() { [new("1")] = [News("N1", Indicted)] };

    private static DocumentRecord Page(string url, string text, JudgmentId? judgment) => NamedOnDocument.Document(text) with
    {
        DocumentId = DocumentId.Of(url),
        Url = url,
        FinalUrl = url,
        JudgmentId = judgment,
        Persons = DocumentReadings.Read(new(DocumentId.Of(url), text, JudgmentId: judgment), null).Persons,
    };

    [Theory]
    [InlineData(Indicted, Indicted, "張文華 2026-03-05 起訴（原句相同，應為轉載），同句罪名：詐欺")]
    [InlineData(Indicted, "臺北地檢署於2026年3月5日依加重詐欺罪嫌起訴張文華。", "張文華 2026-03-05 起訴（當事人、日期與同句罪名類別相同），同句罪名：詐欺")]
    [InlineData("張文華日前遭臺北地檢署提起公訴，全案移由法院審理。", "張文華日前遭臺北地檢署提起公訴，全案移由法院審理。", "張文華 起訴（原句相同，應為轉載）")]
    [InlineData("張文華日前經臺北地方法院裁定羈押，全案由檢方偵辦中。", "張文華日前經臺北地方法院裁定羈押，全案由檢方偵辦中。", "張文華 羈押（是否已執行，請核對原文）（原句相同，應為轉載）")]
    public void The_report_says_the_event_once_with_every_candidate_that_tells_it(string first, string second, string said)
    {
        var input = Two(first, second);
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);

        var report = CaseReport.Of(ReportedCase.Record(), CaseRevisions.First(analysis, Explained(input)));

        Assert.EndsWith($"。不同來源所載視為同一事件：{said}，見於疑似名單 1[S1]、疑似名單 2[S1]。", ReviewedCase.Said(report.Overall, "P39"), StringComparison.Ordinal);
    }

    [Fact]
    public void An_event_told_twice_changes_no_result()
    {
        var (told, twice) = (CaseAnalyzer.Analyze(Two(Indicted, ""), TestDates.AsOf), CaseAnalyzer.Analyze(Two(Indicted, Indicted), TestDates.AsOf));

        Assert.Equal((told.CaseResult(), told.Alerts[0].PairResult, told.Alerts[0].Identity.Decision), (twice.CaseResult(), twice.Alerts[0].PairResult, twice.Alerts[0].Identity.Decision));
    }
}
