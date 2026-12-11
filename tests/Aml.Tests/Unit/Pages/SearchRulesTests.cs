using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// The grounding search's pure rules (external-sources.md#grounding-search-source-3): the queries built from the subject's
/// names, the results' filter (page-URL rules, host allowlist, one result per canonical URL, caps on the provider's text) and
/// the found-page gate; and how a found page enters a Case's input. Invented names.
/// </summary>
public class SearchRulesTests
{
    private const string Offences = "(詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)";
    private const string Procedure = "(起訴 OR 判決 OR 通緝 OR 羈押 OR 地檢署)";
    private const string Regulatory = "(裁罰 OR 警示 OR 撤照 OR 停業)";

    private static string Q(string form, string list, string outcome) => $"\"{form}\" {list}|{outcome}";

    private static string[] Both(string form, string outcome) => [Q(form, Offences, outcome), Q(form, Procedure, outcome)];

    // Decision table: subject kind × name forms present × characters cleaned × a form refused × digits × masked / placeholder.
    // Each row: the names (| between), legal person or not, and every query built (text|outcome), MaxQueries 10 so none is cut.
    [Theory]
    [InlineData("王大明", false, new[] { "\"王大明\" " + Offences + "|SENT", "\"王大明\" " + Procedure + "|SENT" })]
    // A simplified name also gives its Traditional form; a Traditional name gives none of its own.
    [InlineData("王小龙", false, new[] { "\"王小龙\" " + Offences + "|SENT", "\"王小龙\" " + Procedure + "|SENT", "\"王小龍\" " + Offences + "|SENT", "\"王小龍\" " + Procedure + "|SENT" })]
    // A romanised name (Latin script) after the written forms; at most two romanisations.
    [InlineData("王大明|Wang Da-Ming", false, new[] { "\"王大明\" " + Offences + "|SENT", "\"王大明\" " + Procedure + "|SENT", "\"Wang Da-Ming\" " + Offences + "|SENT", "\"Wang Da-Ming\" " + Procedure + "|SENT" })]
    [InlineData("Wang Da Ming|Ta-Ming Wang|Daming Wang", false, new[] { "\"Wang Da Ming\" " + Offences + "|SENT", "\"Wang Da Ming\" " + Procedure + "|SENT", "\"Ta-Ming Wang\" " + Offences + "|SENT", "\"Ta-Ming Wang\" " + Procedure + "|SENT" })]
    // A legal person adds the regulatory list.
    [InlineData("大明實業股份有限公司", true, new[] { "\"大明實業股份有限公司\" " + Offences + "|SENT", "\"大明實業股份有限公司\" " + Procedure + "|SENT", "\"大明實業股份有限公司\" " + Regulatory + "|SENT" })]
    // A masked name, a name hiding who it is, a placeholder and a document number give no query.
    [InlineData("王○明", false, new string[0])]
    [InlineData("王某某", false, new string[0])]
    [InlineData("王**", false, new string[0])]
    [InlineData("-", false, new string[0])]
    [InlineData("A123456789", false, new string[0])]
    [InlineData("王○明|王大明", false, new[] { "\"王大明\" " + Offences + "|SENT", "\"王大明\" " + Procedure + "|SENT" })]
    // A name mixing Latin and CJK letters is not Latin script: it is written, so it gives its Traditional form.
    // The U+0250 (ɐ) row pins the code's boundary of "Latin" (every letter below U+0250, SearchQueries.IsLatin), not a
    // documented rule: IPA Extensions are Latin script in Unicode, so a change to the Unicode script property would rightly
    // move it. Today such a name is written, comes first and does not count among the two romanisations.
    [InlineData("Wang 小龙", false, new[] { "\"Wang 小龙\" " + Offences + "|SENT", "\"Wang 小龙\" " + Procedure + "|SENT", "\"Wang 小龍\" " + Offences + "|SENT", "\"Wang 小龍\" " + Procedure + "|SENT" })]
    [InlineData("Wang Da|Wang Dɐ|Lee Ming", false, new[] { "\"Wang Dɐ\" " + Offences + "|SENT", "\"Wang Dɐ\" " + Procedure + "|SENT", "\"Wang Da\" " + Offences + "|SENT", "\"Wang Da\" " + Procedure + "|SENT", "\"Lee Ming\" " + Offences + "|SENT", "\"Lee Ming\" " + Procedure + "|SENT" })]
    public void Queries_come_from_the_name_forms_alone_each_with_one_keyword_list(string names, bool legalPerson, string[] expected) =>
        Assert.Equal(expected, Built(names, legalPerson));

    // Characters cleaned from a form (after NFKC): ASCII and typographic quotes, a backslash, control and line-break characters
    // are removed; white space collapses to one space; CJK corner brackets are kept.
    [Theory]
    [InlineData("王\"大明\"", "王大明")]
    [InlineData("王＂大明＂", "王大明")]
    [InlineData("王“大明”", "王大明")]
    [InlineData("O'Brien Sean", "OBrien Sean")]
    [InlineData("Sean ‘Lee’", "Sean Lee")]
    [InlineData("王\\大明", "王大明")]
    [InlineData("王\n大明", "王大明")]
    [InlineData("王\x2028大明", "王大明")]
    [InlineData("王\t大明", "王大明")]
    [InlineData("  Wang   Da  Ming ", "Wang Da Ming")]
    [InlineData("王　大明", "王 大明")]
    [InlineData("「王大明」", "「王大明」")]
    [InlineData("王\x202E大明", "王大明")]
    [InlineData("王\x00AD大\xFEFF明\x200D", "王大明")]
    [InlineData("王\xE000大明", "王大明")]
    [InlineData("王\x0378大明", "王大明")]
    public void A_name_form_is_built_from_safe_characters_only(string name, string form) =>
        Assert.Equal(Both(form, "SENT"), Built(name, false));

    // Removed before the checks too: format characters (zero-width, bidi, soft hyphen, BOM), unassigned, private-use and
    // orphan-surrogate code points, and the pipe. Then a form holding fewer than two letters is FORM_REFUSED; a form left
    // empty is no name. One name each (Build directly: the other tests split names on the pipe).
    [Theory]
    [InlineData("\x200Bsite:example.com 張文華", "site:example.com 張文華", "FORM_REFUSED")]
    [InlineData("Chang O\x200BR Hua", "Chang OR Hua", "FORM_REFUSED")]
    [InlineData("\x200B-Hua", "-Hua", "FORM_REFUSED")]
    [InlineData("\"張\"", "張", "FORM_REFUSED")]
    [InlineData("!", "!", "FORM_REFUSED")]
    [InlineData("Wang | Lee", "Wang Lee", "SENT")]
    [InlineData("Wang|OR Lee", "WangOR Lee", "SENT")]
    [InlineData("「site:example.com」 張文華", "「site:example.com」 張文華", "FORM_REFUSED")]
    [InlineData("張文華 『inurl:x』", "張文華 『inurl:x』", "FORM_REFUSED")]
    [InlineData("Chang OR 1234", "Chang OR 1234", "FORM_REFUSED")]
    public void Invisible_characters_and_the_pipe_are_removed_before_a_form_is_checked(string name, string form, string outcome) =>
        Assert.Equal(Both(form, outcome), SearchQueries.Build([name], false, 10).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}"));

    [Fact]
    public void A_name_of_invisible_characters_alone_is_no_form() =>
        Assert.Empty(SearchQueries.Build(["\x200B"], false, 10));

    // An orphan surrogate is removed (built here: theory data would not carry it intact).
    [Fact]
    public void An_orphan_surrogate_is_removed() =>
        Assert.Equal(Both("王大明", "SENT"), SearchQueries.Build(["王" + (char)0xD800 + "大明"], false, 10).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}"));

    // A form that, once cleaned, holds a search operator as a word, or is over 100 characters, is FORM_REFUSED: recorded, not sent.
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
    // Two letters are enough; a minus standing alone between words is no operator (an exclusion needs it attached to a term).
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

    // Four or more digits in total (any Unicode digit, across separators) give no sent query; three are sent. A form both
    // refused and with too many digits is FORM_REFUSED (Invisible_characters_…, "Chang OR 1234").
    [Theory]
    [InlineData("王大明123", "王大明123", "SENT")]
    [InlineData("王大明1-2-3", "王大明1-2-3", "SENT")]
    [InlineData("王大明1234", "王大明1234", "TOO_MANY_DIGITS")]
    [InlineData("王大明12-34", "王大明12-34", "TOO_MANY_DIGITS")]
    [InlineData("王大明1 2 3 4", "王大明1 2 3 4", "TOO_MANY_DIGITS")]
    [InlineData("王大明１２３４", "王大明1234", "TOO_MANY_DIGITS")]
    [InlineData("王大明١٢٣٤", "王大明١٢٣٤", "TOO_MANY_DIGITS")]
    public void A_form_with_four_or_more_digits_in_total_is_not_sent(string name, string form, string outcome) =>
        Assert.Equal(Both(form, outcome), Built(name, false));

    private static IEnumerable<string> Built(string names, bool legalPerson, int maxQueries = 10) =>
        SearchQueries.Build(names.Split('|'), legalPerson, maxQueries).Select(q => $"{q.Text}|{EnumCodes.Code(q.Outcome)}");

    // Boundary of Search:MaxQueries over six possible queries (three forms × two lists): the first kept, form by form.
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(6, 6)]
    [InlineData(7, 6)]
    public void At_most_MaxQueries_are_kept_in_form_then_list_order(int maxQueries, int kept)
    {
        string[] all = [Q("王小龙", Offences, "SENT"), Q("王小龙", Procedure, "SENT"), Q("王小龍", Offences, "SENT"), Q("王小龍", Procedure, "SENT"),
            Q("Wang Xiaolong", Offences, "SENT"), Q("Wang Xiaolong", Procedure, "SENT")];
        Assert.Equal(all.Take(kept), Built("王小龙|Wang Xiaolong", false, maxQueries));
    }

    // The keyword lists are a parameter: another country profile replaces them; one for legal persons only is skipped for a person.
    [Fact]
    public void Another_profile_s_keyword_lists_replace_taiwan_s()
    {
        KeywordList[] lists = [new("A", ["詐欺罪"]), new("B", ["法人"], LegalPersonOnly: true)];
        Assert.Equal([("\"山田太郎\" (詐欺罪)", "A")], SearchQueries.Build(["山田太郎"], false, 4, lists).Select(q => (q.Text, q.KeywordList)));
        Assert.Equal(["A", "B"], SearchQueries.Build(["山田商事"], true, 4, lists).Select(q => q.KeywordList));
    }

    // Each outcome, and the allowlist's host rules: exact vs leading-dot suffix, a look-alike, case, IDN, a trailing dot, a port.
    [Theory]
    [InlineData("https://news.example.com/a", "news.example.com", "KEPT", null)]
    [InlineData("https://a.news.example.com/a", "news.example.com", "NOT_ALLOWED", null)]
    [InlineData("https://a.example.com/a", ".example.com", "KEPT", null)]
    [InlineData("https://x.a.example.com/a", ".example.com", "KEPT", null)]
    [InlineData("https://example.com/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://evil-example.com/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://example.com.evil.test/a", ".example.com", "NOT_ALLOWED", null)]
    [InlineData("https://evil-example.com/a", "example.com", "NOT_ALLOWED", null)]
    [InlineData("HTTPS://NEWS.EXAMPLE.COM/A", "news.example.com", "KEPT", null)]
    [InlineData("https://news.example.com/a", "News.Example.COM", "KEPT", null)]
    [InlineData("https://news.example.com./a", "news.example.com", "KEPT", null)]
    [InlineData("https://news.example.com/a", "news.example.com.", "KEPT", null)]
    [InlineData("https://例子.台灣/a", "例子.台灣", "KEPT", null)]
    [InlineData("https://xn--fsqu00a.xn--kpry57d/a", "例子.台灣", "KEPT", null)]
    [InlineData("https://例子.台灣/a", "xn--fsqu00a.xn--kpry57d", "KEPT", null)]
    [InlineData("https://news.example.com:443/a", "news.example.com", "KEPT", null)]
    [InlineData("https://news.example.com:8443/a", "news.example.com", "URL_REFUSED", "a port other than 80 or 443")]
    [InlineData("ftp://news.example.com/a", "news.example.com", "URL_REFUSED", "not http or https")]
    [InlineData("https://user:pw@news.example.com/a", "news.example.com", "URL_REFUSED", "a user name or password in the URL")]
    [InlineData("/a/b", "news.example.com", "URL_REFUSED", "not an absolute URL")]
    [InlineData("https://news.example.com/a", null, "NOT_ALLOWED", null)]
    public void A_result_is_kept_only_when_its_canonical_host_is_allowed(string url, string? entry, string outcome, string? rule)
    {
        var result = Assert.Single(SearchFilter.Filter([(1, [new WebSearchResult(1, url, "t", "snippet")])], entry is null ? [] : [SearchFilter.Entry(entry)!]));
        Assert.Equal((outcome, rule), (EnumCodes.Code(result.Outcome), result.Rule));
        Assert.Equal(outcome == "KEPT" ? PageUrl.PageId(PageUrl.Read(url).Canonical!) : null, result.PageId);
    }

    // Queries in order; each query's first ten results as the provider gave them, then by rank; one result per canonical
    // URL across queries, the first kept; a result not allowed stays NOT_ALLOWED however often it comes.
    [Fact]
    public void Results_are_taken_ten_a_query_by_rank_and_deduplicated_by_canonical_url_first_kept()
    {
        IReadOnlyList<WebSearchResult> first = [new(2, "https://news.example.com/b", null, null), new(1, "https://news.example.com/a#top", null, null),
            .. Enumerable.Range(3, 8).Select(i => new WebSearchResult(i, $"https://news.example.com/r{i}", null, null)),
            new(0, "https://news.example.com/eleventh", null, null), new(-1, "https://news.example.com/twelfth", null, null)];
        IReadOnlyList<WebSearchResult> second = [new(1, "https://NEWS.example.com/a?utm_source=feed", null, null), new(2, "https://other.example.org/x", null, null),
            new(3, "https://other.example.org/x", null, null)];

        var results = SearchFilter.Filter([(1, first), (2, second)], ["news.example.com"]);

        Assert.Equal(13, results.Count);
        Assert.Equal([(1, 1, "KEPT"), (1, 2, "KEPT")], results.Take(2).Select(r => (r.Query, r.Rank, EnumCodes.Code(r.Outcome))));
        Assert.Equal(Enumerable.Range(1, 10), results.Where(r => r.Query == 1).Select(r => r.Rank));
        Assert.Equal([(2, 1, "DUPLICATE_URL"), (2, 2, "NOT_ALLOWED"), (2, 3, "NOT_ALLOWED")], results.Skip(10).Select(r => (r.Query, r.Rank, EnumCodes.Code(r.Outcome))));
        Assert.Equal(PageUrl.PageId("https://news.example.com/a"), results[0].PageId);
    }

    // The provider's text is capped where it is stored and returned: a URL over 2,048 characters is refused and kept cut to
    // 2,048; a title is kept to 300.
    [Fact]
    public void A_result_s_url_and_title_are_capped()
    {
        var url = "https://news.example.com/" + new string('a', 3000);
        var result = Assert.Single(SearchFilter.Filter([(1, [new WebSearchResult(1, url, new string('題', 400), null)])], ["news.example.com"]));
        Assert.Equal(("URL_REFUSED", "over 2048 characters", url[..2048], 300), (EnumCodes.Code(result.Outcome), result.Rule, result.Url, result.Title!.Length));
    }

    // A cap never cuts a surrogate pair in two: the pair straddling it is left out whole.
    [Fact]
    public void A_cap_falling_inside_a_surrogate_pair_keeps_the_pair_out()
    {
        const string pair = "\U00020000";
        var url = "https://news.example.com/" + new string('a', 2047 - 25) + pair + "b";
        var result = Assert.Single(SearchFilter.Filter([(1, [new WebSearchResult(1, url, new string('t', 299) + pair + "u", null)])], ["news.example.com"]));
        Assert.Equal((url[..2047], new string('t', 299)), (result.Url, result.Title));
    }

    [Theory]
    [InlineData("news.example.com", "news.example.com")]
    [InlineData(" .Example.COM. ", ".example.com")]
    [InlineData("例子.台灣", "xn--fsqu00a.xn--kpry57d")]
    [InlineData("", null)]
    [InlineData(".", null)]
    [InlineData("example.com/news", null)]
    [InlineData("example.com:443", null)]
    [InlineData("*.example.com", null)]
    [InlineData("user@example.com", null)]
    // A suffix entry needs two labels or more and must not be a generic public suffix (a short list kept as data).
    [InlineData(".com", null)]
    [InlineData(".tw", null)]
    [InlineData(".34", null)]
    [InlineData(".com.tw", null)]
    [InlineData(".co.uk", null)]
    [InlineData(".com.cn", null)]
    [InlineData(".com.hk", null)]
    [InlineData(".co.jp", null)]
    [InlineData(".gov.tw", ".gov.tw")]
    [InlineData(".judicial.gov.tw", ".judicial.gov.tw")]
    // An IP literal is no host name.
    [InlineData("10.0.0.1", null)]
    [InlineData(".10.0.0.1", null)]
    [InlineData("[::1]", null)]
    [InlineData("::1", null)]
    [InlineData("10。0。0。1", null)] // ideographic full stops: an IP literal once mapped to ASCII
    // Characters and lengths a host name cannot have (IDN with STD3 rules).
    [InlineData("a?b.example.com", null)]
    [InlineData("a#b.example.com", null)]
    [InlineData("a\\b.example.com", null)]
    [InlineData("a%b.example.com", null)]
    [InlineData("_a.example.com", null)]
    [InlineData("a..example.com", null)]
    [InlineData("-a.example.com", null)]
    public void An_allowlist_entry_is_a_host_name_in_its_matched_form_or_none(string entry, string? matched) =>
        Assert.Equal(matched, SearchFilter.Entry(entry));

    // A label of 63 characters is kept, 64 not; a name of 253 characters is kept, 254 not.
    [Theory]
    [InlineData("63", true)]
    [InlineData("64", false)]
    [InlineData("63.63.63.58", true)]
    [InlineData("63.63.63.59", false)]
    public void An_allowlist_entry_keeps_to_63_characters_a_label_and_253_a_name(string labelLengths, bool kept)
    {
        var entry = string.Join('.', labelLengths.Split('.').Select(n => new string('a', int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)))) + ".tw";
        Assert.Equal(kept ? entry : null, SearchFilter.Entry(entry));
    }

    // An IP-literal host is never allowed, whatever the entries say.
    [Theory]
    [InlineData("https://10.0.0.1/a", ".0.0.1")]
    [InlineData("https://10.0.0.1/a", "10.0.0.1")]
    [InlineData("https://[::1]/a", "[::1]")]
    public void An_ip_literal_host_is_never_allowed(string url, string entry) =>
        Assert.False(SearchFilter.Allowed(url, [entry]));

    // The one test for a result's URL and a found page's final URL: a host on the list, or under a leading-dot entry, is
    // allowed; any other is not, and neither is a URL breaking a page-URL rule, whatever its host.
    [Theory]
    [InlineData("https://news.example.com/a", true)]
    [InlineData("https://x.judicial.gov.tw/a", true)]
    [InlineData("https://other.example.com/a", false)]
    [InlineData("ftp://news.example.com/a", false)]
    [InlineData("https://news.example.com:8443/a", false)]
    [InlineData("/a/b", false)]
    public void A_url_is_allowed_only_on_a_listed_host_and_within_the_page_url_rules(string url, bool allowed) =>
        Assert.Equal(allowed, SearchFilter.Allowed(url, ["news.example.com", ".judicial.gov.tw"]));

    // The page wait: 0 to half of Batch:Timeout (2 min here: 60 s).
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void Settings_at_their_valid_bounds_start(double pageWaitSeconds)
    {
        new SearchOptions { MaxQueries = 0, AllowedHosts = [], PageWait = TimeSpan.FromSeconds(pageWaitSeconds) }.Validate(TimeSpan.FromMinutes(2));
        Assert.Empty(new SearchOptions { MaxQueries = 0, AllowedHosts = [] }.Entries());
    }

    // The page wait above half of Batch:Timeout (61 s of 2 min), or above 300 s (301 s of 20 min), or not whole seconds (1.5 s)
    // stops the start; 300 s of 20 min does not. With a wait, more queries than one wait's pages hold (51 × 10 results > 500,
    // IReceivedPages.MaxWaitedPageIds) stops it; 50 does not, nor 51 with no wait.
    [Theory]
    [InlineData(-1, 60, "x.example.com", 30, 2, true)]
    [InlineData(4, 0, "x.example.com", 30, 2, true)]
    [InlineData(4, 60, "x.example.com/a", 30, 2, true)]
    [InlineData(4, 60, "x.example.com", -1, 2, true)]
    [InlineData(4, 60, "x.example.com", 61, 2, true)]
    [InlineData(4, 60, "x.example.com", 301, 20, true)]
    [InlineData(4, 60, "x.example.com", 300, 20, false)]
    [InlineData(4, 60, "x.example.com", 1.5, 2, true)]
    [InlineData(51, 60, "x.example.com", 30, 2, true)]
    [InlineData(50, 60, "x.example.com", 30, 2, false)]
    [InlineData(51, 60, "x.example.com", 0, 2, false)]
    public void Settings_that_cannot_work_stop_the_start(int maxQueries, double waitMinutes, string host, double pageWaitSeconds, double batchMinutes, bool stops)
    {
        var options = new SearchOptions
        {
            MaxQueries = maxQueries,
            MaxWait = TimeSpan.FromMinutes(waitMinutes),
            AllowedHosts = [host],
            PageWait = TimeSpan.FromSeconds(pageWaitSeconds),
        };

        var e = Record.Exception(() => options.Validate(TimeSpan.FromMinutes(batchMinutes)));

        Assert.Equal(stops, e is InvalidOperationException);
    }

    // The found-page gate, page status × final URL × judgment × wait: only a page read, on an allowed host after its
    // redirects, and not judged NOT_NEGATIVE is pinned; a missing judgment (no judge, UNANSWERED) is read further. A PENDING
    // page has no use while the run may wait, and is PAGE_NOT_SETTLED once it may not. A null final URL (the rows with none)
    // is the page's own URL, the one the result was kept for.
    [Theory]
    [InlineData("READ", null, null, null, false, "PINNED")]
    [InlineData("READ", "UNANSWERED", null, null, false, "PINNED")]
    [InlineData("READ", "JUDGED", "KEY", null, false, "PINNED")]
    [InlineData("READ", "JUDGED", "REFERENCE", null, false, "PINNED")]
    [InlineData("READ", "JUDGED", "COUNTED", null, false, "PINNED")]
    [InlineData("READ", "JUDGED", "NOT_NEGATIVE", null, false, "JUDGED_NOT_NEGATIVE")]
    [InlineData("READ", "JUDGED", "KEY", "https://news.example.com/moved", false, "PINNED")]
    [InlineData("READ", "JUDGED", "KEY", "https://a.news.example.com/moved", false, "PAGE_OFF_ALLOWLIST")]
    [InlineData("READ", null, null, "https://evil.example.org/x", false, "PAGE_OFF_ALLOWLIST")]
    [InlineData("READ", "JUDGED", "NOT_NEGATIVE", "https://evil.example.org/x", false, "PAGE_OFF_ALLOWLIST")]
    [InlineData("REFUSED", null, null, null, false, "PAGE_NOT_READ")]
    [InlineData("FAILED", null, null, null, false, "PAGE_NOT_READ")]
    [InlineData("PENDING", null, null, null, false, null)]
    [InlineData("PENDING", null, null, null, true, "PAGE_NOT_SETTLED")]
    public void A_found_page_is_pinned_only_when_read_on_an_allowed_host_and_not_judged_not_negative(string status, string? judged, string? tier, string? finalUrl,
        bool waitOver, string? use)
    {
        var judgment = judged is null ? null : new PageJudgment(EnumCodes.ParseCode<PageJudgmentStatus>(judged), null, false,
            tier is null ? null : EnumCodes.ParseCode<PageTier>(tier), [], "v");
        var page = new PageRecord(new string('a', 64), "https://news.example.com/a", EnumCodes.ParseCode<PageStatus>(status), DateTimeOffset.UnixEpoch,
            FinalUrl: finalUrl, Judgment: judgment);
        var settled = FoundPages.Settle(new SearchResult(1, 1, page.Url, null, SearchResultOutcome.Kept, PageId: page.PageId), page, ["news.example.com"], waitOver);
        Assert.Equal((status, judged, tier, use), (EnumCodes.Code(settled.PageStatus!.Value), settled.JudgmentStatus is { } j ? EnumCodes.Code(j) : null,
            settled.Tier is { } t ? EnumCodes.Code(t) : null, settled.Use is { } u ? EnumCodes.Code(u) : null));
    }

    // One page in a Case's input both as a received page and as a found page, whichever came first: one page, read as
    // received (SOURCE_PAGE), its persons screened once. Keys in a folder, split by / or \, read the same on every operating
    // system (ProfileFileNames.LastSegment).
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, @"in\")]
    [InlineData(false, @"in\")]
    [InlineData(true, "in/")]
    public void A_page_both_received_and_found_is_one_received_page(bool foundFirst, string folder)
    {
        const string name = "司徒明德";
        var page = Page($"被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。");
        var snapshot = PageSnapshots.Write(page);
        var input = ListSearchFiles.Case(name).ToDictionary(f => folder + f.Key, f => f.Value);
        if (foundFirst) input[folder + PageSnapshots.FoundFileName(page.PageId)] = snapshot;
        input[folder + PageSnapshots.FileName(page.PageId)] = snapshot;
        if (!foundFirst) input[folder + PageSnapshots.FoundFileName(page.PageId)] = snapshot;

        var read = TxtCaseReader.ReadFiles(input);
        var screened = Assert.Single(CaseAnalyzer.Analyze(read, TestDates.AsOf).Pages!);

        Assert.Equal((1, (IReadOnlyList<string>?)null), (read.Pages!.Count, read.FoundPageIds));
        Assert.Equal([(name, RetrievalMode.SourcePage)], screened.Persons.Select(p => (p.Name, p.Mode)));
        Assert.DoesNotContain(PageSnapshots.FoundFileName(page.PageId), read.SourceHashes!.Keys);
        Assert.Contains(PageSnapshots.FileName(page.PageId), read.SourceHashes.Keys);
        Assert.DoesNotContain(read.SourceHashes.Keys, k => k.Contains('/', StringComparison.Ordinal) || k.Contains('\\', StringComparison.Ordinal));
    }

    // A legal-person subject through a found page: the firm its judgment names is a candidate as on a received page. A firm
    // row has no retrieval mode of its own; the page's mode is on its persons' rows (none here).
    [Fact]
    public void A_firm_named_on_a_found_page_is_a_candidate_of_a_legal_person()
    {
        const string firm = "大明實業股份有限公司";
        var page = Page($"金管會今日裁罰{firm}新臺幣三百萬元。") with
        {
            Persons = [],
            Judgment = new PageJudgment(PageJudgmentStatus.Judged, PageCategory.Regulatory, false, PageTier.Key, [new PageParty(firm, PagePartyKind.Firm)], "v"),
        };
        var input = new Dictionary<string, string>(ListSearchFiles.Case(firm, taxId: "12345675")) { [PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page) };

        var read = TxtCaseReader.ReadFiles(input);
        var analysis = CaseAnalyzer.Analyze(read, TestDates.AsOf);

        Assert.Equal([page.PageId], read.FoundPageIds);
        Assert.True(Assert.Single(Assert.Single(analysis.Pages!).Firms!).Candidate);
        Assert.Contains(analysis.Hits, h => h.Profile.ProfileKey == $"WEB:{page.PageId}-F1");
    }

    private static PageRecord Page(string text)
    {
        const string url = "https://news.example.com/a";
        var id = PageUrl.PageId(url);
        var reading = PageReadings.Read(id, text, null, []);
        return new PageRecord(id, url, PageStatus.Read, DateTimeOffset.UnixEpoch, FinalUrl: url, MediaType: "text/html",
            FetchedAt: DateTimeOffset.UnixEpoch, ContentHash: PageSnapshots.TextHash(text), Text: text, Persons: reading.Persons, OtherEvents: reading.OtherEvents);
    }
}
