using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(SearchQueries), typeof(SearchFilter), typeof(FoundPages))]
public class SearchRulesTests
{
    private const string Offences = "(詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)";
    private const string Procedure = "(起訴 OR 判決 OR 通緝 OR 羈押 OR 地檢署)";
    private const string Regulatory = "(裁罰 OR 警示 OR 撤照 OR 停業)";

    private static string Q(string form, string list, string outcome) => $"\"{form}\" {list}|{outcome}";

    private static string[] Both(string form, string outcome) => [Q(form, Offences, outcome), Q(form, Procedure, outcome)];

    [Theory]
    [InlineData("王小龙", false, new[] { "\"王小龙\" " + Offences + "|SENT", "\"王小龙\" " + Procedure + "|SENT", "\"王小龍\" " + Offences + "|SENT", "\"王小龍\" " + Procedure + "|SENT" })]
    [InlineData("Wang Da Ming|Ta-Ming Wang|Daming Wang", false, new[] { "\"Wang Da Ming\" " + Offences + "|SENT", "\"Wang Da Ming\" " + Procedure + "|SENT", "\"Ta-Ming Wang\" " + Offences + "|SENT", "\"Ta-Ming Wang\" " + Procedure + "|SENT" })]
    [InlineData("大明實業股份有限公司", true, new[] { "\"大明實業股份有限公司\" " + Offences + "|SENT", "\"大明實業股份有限公司\" " + Procedure + "|SENT", "\"大明實業股份有限公司\" " + Regulatory + "|SENT" })]
    [InlineData("王某某", false, new string[0])]
    [InlineData("王**", false, new string[0])]
    [InlineData("-", false, new string[0])]
    [InlineData("A123456789", false, new string[0])]
    [InlineData("王○明|王大明", false, new[] { "\"王大明\" " + Offences + "|SENT", "\"王大明\" " + Procedure + "|SENT" })]
    [InlineData("Wang 小龙", false, new[] { "\"Wang 小龙\" " + Offences + "|SENT", "\"Wang 小龙\" " + Procedure + "|SENT", "\"Wang 小龍\" " + Offences + "|SENT", "\"Wang 小龍\" " + Procedure + "|SENT" })]
    [InlineData("Wang Da|Wang Dɐ|Lee Ming", false, new[] { "\"Wang Dɐ\" " + Offences + "|SENT", "\"Wang Dɐ\" " + Procedure + "|SENT", "\"Wang Da\" " + Offences + "|SENT", "\"Wang Da\" " + Procedure + "|SENT", "\"Lee Ming\" " + Offences + "|SENT", "\"Lee Ming\" " + Procedure + "|SENT" })]
    public void Queries_come_from_the_name_forms_alone_each_with_one_keyword_list(string names, bool legalPerson, string[] expected) =>
        Assert.Equal(expected, Built(names, legalPerson));

    [Theory]
    [InlineData("王\"大明\"", "王大明")]
    [InlineData("王＂大明＂", "王大明")]
    [InlineData("王“大明”", "王大明")]
    [InlineData("O'Brien Sean", "OBrien Sean")]
    [InlineData("王\\大明", "王大明")]
    [InlineData("王\n大明", "王大明")]
    [InlineData("王\x2028大明", "王大明")]
    [InlineData("  Wang   Da  Ming ", "Wang Da Ming")]
    [InlineData("王　大明", "王 大明")]
    [InlineData("「王大明」", "「王大明」")]
    [InlineData("王\x00AD大\xFEFF明\x200D", "王大明")]
    [InlineData("王\xE000大明", "王大明")]
    [InlineData("王\x0378大明", "王大明")]
    public void A_name_form_is_built_from_safe_characters_only(string name, string form) =>
        Assert.Equal(Both(form, "SENT"), Built(name, false));

    [Theory]
    [InlineData("\x200Bsite:example.com 張文華", "site:example.com 張文華", "FORM_REFUSED")]
    [InlineData("Chang O\x200BR Hua", "Chang OR Hua", "FORM_REFUSED")]
    [InlineData("\"張\"", "張", "FORM_REFUSED")]
    [InlineData("Wang | Lee", "Wang Lee", "SENT")]
    [InlineData("Wang|OR Lee", "WangOR Lee", "SENT")]
    [InlineData("「site:example.com」 張文華", "「site:example.com」 張文華", "FORM_REFUSED")]
    [InlineData("Chang OR 1234", "Chang OR 1234", "FORM_REFUSED")]
    public void Invisible_characters_and_the_pipe_are_removed_before_a_form_is_checked(string name, string form, string outcome) =>
        Assert.Equal(Both(form, outcome), SearchQueries.Build([name], SearchQueries.ListsFor(legalPerson: false), 10).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}"));

    [Fact]
    public void A_name_of_invisible_characters_alone_is_no_form() =>
        Assert.Empty(SearchQueries.Build(["\x200B"], SearchQueries.ListsFor(legalPerson: false), 10));

    [Fact]
    public void An_orphan_surrogate_is_removed() =>
        Assert.Equal(Both("王大明", "SENT"), SearchQueries.Build(["王" + (char)0xD800 + "大明"], SearchQueries.ListsFor(legalPerson: false), 10).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}"));

    [Theory]
    [InlineData("Wang OR Lee", "Wang OR Lee", "FORM_REFUSED")]
    [InlineData("Wang AND Lee", "Wang AND Lee", "FORM_REFUSED")]
    [InlineData("Wang or Lee", "Wang or Lee", "SENT")]
    [InlineData("Wang -Lee", "Wang -Lee", "FORM_REFUSED")]
    [InlineData("Wang Da-Ming", "Wang Da-Ming", "SENT")]
    [InlineData("site:example.com Wang", "site:example.com Wang", "FORM_REFUSED")]
    [InlineData("Wang inurl:x", "Wang inurl:x", "FORM_REFUSED")]
    [InlineData("Wang INTITLE:x", "Wang INTITLE:x", "FORM_REFUSED")]
    [InlineData("Wang filetype:pdf", "Wang filetype:pdf", "FORM_REFUSED")]
    [InlineData("Wang (Lee)", "Wang (Lee)", "FORM_REFUSED")]
    [InlineData("王（大明）", "王(大明)", "FORM_REFUSED")]
    [InlineData("王明", "王明", "SENT")]
    [InlineData("Wang - Lee", "Wang - Lee", "SENT")]
    public void A_form_holding_a_search_operator_is_refused(string name, string form, string outcome) =>
        Assert.Equal(Both(form, outcome), Built(name, false));

    [Theory]
    [InlineData(100, "SENT")]
    [InlineData(101, "FORM_REFUSED")]
    public void A_form_over_100_characters_is_refused(int length, string outcome)
    {
        var name = "Wang " + new string('a', length - 5);
        Assert.Equal(Both(name, outcome), Built(name, false));
    }

    [Theory]
    [InlineData("王大明123", "王大明123", "SENT")]
    [InlineData("王大明1 2 3 4", "王大明1 2 3 4", "TOO_MANY_DIGITS")]
    [InlineData("王大明１２３４", "王大明1234", "TOO_MANY_DIGITS")]
    [InlineData("王大明١٢٣٤", "王大明١٢٣٤", "TOO_MANY_DIGITS")]
    public void A_form_with_four_or_more_digits_in_total_is_not_sent(string name, string form, string outcome) =>
        Assert.Equal(Both(form, outcome), Built(name, false));

    private static IEnumerable<string> Built(string names, bool legalPerson, int maxQueries = 10) =>
        SearchQueries.Build(names.Split('|'), SearchQueries.ListsFor(legalPerson), maxQueries).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}");

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(5, 5)]
    [InlineData(7, 6)]
    public void At_most_MaxQueries_are_kept_in_form_then_list_order(int maxQueries, int kept)
    {
        string[] all = [Q("王小龙", Offences, "SENT"), Q("王小龙", Procedure, "SENT"), Q("王小龍", Offences, "SENT"), Q("王小龍", Procedure, "SENT"),
            Q("Wang Xiaolong", Offences, "SENT"), Q("Wang Xiaolong", Procedure, "SENT")];
        Assert.Equal(all.Take(kept), Built("王小龙|Wang Xiaolong", false, maxQueries));
    }

    [Fact]
    public void Another_profile_s_keyword_lists_replace_taiwan_s()
    {
        KeywordList[] lists = [new("A", ["詐欺罪"]), new("B", ["法人"], LegalPersonOnly: true)];
        Assert.Equal([("\"山田太郎\" (詐欺罪)", "A")], SearchQueries.Build(["山田太郎"], SearchQueries.ListsFor(false, lists), 4).Select(q => (q.Text, q.KeywordList)));
        Assert.Equal(["A", "B"], SearchQueries.Build(["山田商事"], SearchQueries.ListsFor(true, lists), 4).Select(q => q.KeywordList));
    }

    [Theory]
    [InlineData("https://a.news.example.com/a", "news.example.com", "NOT_ALLOWED", null)]
    [InlineData("https://x.a.example.com/a", ".example.com", "ALLOWED", null)]
    [InlineData("https://example.com/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://evil-example.com/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://example.com.evil.test/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://例子.台灣/a", "例子.台灣", "ALLOWED", null)]
    [InlineData("https://news.example.com:8443/a", "news.example.com", "URL_REFUSED", "a port other than 80 or 443")]
    [InlineData("https://news.example.com/a", null, "NOT_ALLOWED", null)]
    public void A_result_is_kept_only_when_its_canonical_host_is_allowed(string url, string? entry, string outcome, string? rule)
    {
        var result = Assert.Single(Filtered([[new WebSearchResult(1, url, "t")]], entry is null ? [] : [PageHosts.Entry(entry)!]));
        Assert.Equal((outcome, rule), (EnumCodes.Code(result.Outcome), result.Rule));
        Assert.Equal(outcome == "ALLOWED" ? DocumentId.Of(PageUrl.Read(url).Canonical!) : null, result.DocumentId);
    }

    private static IReadOnlyList<SearchResult> Filtered(IReadOnlyList<IReadOnlyList<WebSearchResult>> queries, string[] entries) =>
        queries.Select((found, i) => (Query: i + 1, Found: SearchFilter.Judge(found, entries)))
            .Aggregate((IReadOnlyList<SearchResult>)[], (earlier, next) => SearchFilter.Joined(earlier, next.Query, next.Found));

    [Fact]
    public void Results_are_ordered_by_rank_and_deduplicated_by_canonical_url_first_kept()
    {
        IReadOnlyList<WebSearchResult> first = [new(2, "https://news.example.com/b", null, null), new(1, "https://news.example.com/a#top", null, null),
            new(3, "https://news.example.com/b?utm_source=feed", null, null)];
        IReadOnlyList<WebSearchResult> second = [new(1, "https://NEWS.example.com/a?utm_source=feed", null, null), new(2, "https://other.example.org/x", null, null),
            new(3, "https://other.example.org/x", null, null), new(4, "https://news.example.com/c", null, null)];

        var results = Filtered([first, second], ["news.example.com"]);

        Assert.Equal([(1, 1, "ALLOWED"), (1, 2, "ALLOWED"), (1, 3, "DUPLICATE_URL"), (2, 1, "DUPLICATE_URL"), (2, 2, "NOT_ALLOWED"), (2, 3, "NOT_ALLOWED"), (2, 4, "ALLOWED")],
            results.Select(r => (r.Query, r.Rank, EnumCodes.Code(r.Outcome))));
        Assert.Equal([DocumentId.Of("https://news.example.com/a"), DocumentId.Of("https://news.example.com/b"), DocumentId.Of("https://news.example.com/c")], results.Select(r => r.DocumentId).OfType<DocumentId>());
    }

    [Fact]
    public void A_run_counts_the_documents_it_should_have_read_and_did_not()
    {
        static string Url(string page) => $"https://news.example.com/{page}";
        static SearchResult Kept(string page, DocumentOutcome use) => new(1, 1, Url(page), null, SearchResultOutcome.Allowed, DocumentId: DocumentId.Of(Url(page)), Use: use);
        static SearchResult Unsent(int query, string page) => new(query, 1, Url(page), null, SearchResultOutcome.NotSubmitted);
        IReadOnlyList<SearchResult> read = [Kept("d", DocumentOutcome.Pinned), Unsent(2, "d"), Kept("e", DocumentOutcome.AssessedNotNegative), Kept("f", DocumentOutcome.PageOffAllowlist),
            new(1, 5, "https://other.example.org/x", null, SearchResultOutcome.NotAllowed)];

        Assert.Equal(0, FoundPages.NotRead(read));
        Assert.Equal(3, FoundPages.NotRead([.. read, Kept("a", DocumentOutcome.DocumentNotRead), Unsent(1, "b"), Unsent(2, "b#top"), Kept("c", DocumentOutcome.DocumentNotSettled)]));
    }

    [Theory]
    [InlineData("READ", null, null, null, "PINNED")]
    [InlineData("READ", "UNANSWERED", null, null, "PINNED")]
    [InlineData("READ", "ASSESSED", "COUNTED", null, "PINNED")]
    [InlineData("READ", "ASSESSED", "NOT_NEGATIVE", null, "ASSESSED_NOT_NEGATIVE")]
    [InlineData("READ", "ASSESSED", "KEY", "https://news.example.com/moved", "PINNED")]
    [InlineData("READ", "ASSESSED", "KEY", "https://a.news.example.com/moved", "PAGE_OFF_ALLOWLIST")]
    [InlineData("READ", "ASSESSED", "NOT_NEGATIVE", "https://evil.example.org/x", "PAGE_OFF_ALLOWLIST")]
    [InlineData("REFUSED", null, null, null, "DOCUMENT_NOT_READ")]
    public void A_found_page_is_pinned_only_when_read_on_an_allowed_host_and_not_assessed_not_negative(string status, string? assessed, string? tier, string? finalUrl, string use)
    {
        PageTier? assessedTier = tier is null ? null : EnumCodes.ParseCode<PageTier>(tier);
        var assessment = assessed is null ? null : new PageAssessment(EnumCodes.ParseCode<PageAssessmentStatus>(assessed), null, false, assessedTier, [], "v");
        var document = new DocumentRecord(DocumentId.Parse(new string('a', 64)), "https://news.example.com/a", EnumCodes.ParseCode<DocumentStatus>(status), DateTimeOffset.UnixEpoch,
            FinalUrl: finalUrl, PageAssessment: assessment);
        var settled = FoundPages.Settle(new SearchResult(1, 1, document.Url, null, SearchResultOutcome.Allowed, DocumentId: document.DocumentId), document, ["news.example.com"]);
        Assert.Equal((status, assessed, tier, use), (EnumCodes.Code(settled.DocumentStatus!.Value), settled.AssessmentStatus is { } j ? EnumCodes.Code(j) : null,
            settled.Tier is { } t ? EnumCodes.Code(t) : null, settled.Use is { } u ? EnumCodes.Code(u) : null));
    }
}
