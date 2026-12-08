using System.Globalization;
using System.Text;
using Aml.Core.Normalization;
using Aml.Core.Shared;

namespace Aml.Core.Pages;

/// <summary>
/// The grounding search's queries (external-sources.md#grounding-search-source-3): built from the subject's names only, each
/// name form quoted and combined with one fixed keyword list. Nothing else of the customer enters a query.
/// </summary>
public static class SearchQueries
{
    /// <summary>Results asked for and kept per query: the bank specification's 「搜尋引擎結果前 10 筆」.</summary>
    public const int ResultsPerQuery = 10;

    /// <summary>Romanised spellings (the subject's own Latin-script names) used at most.</summary>
    public const int MaxRomanisations = 2;

    /// <summary>The digits a name form may hold in total (system-overview.md#external-lookups); one more and it is not sent.</summary>
    public const int MaxDigits = 3;

    /// <summary>The characters a name form may have once cleaned; a longer one is not sent.</summary>
    public const int MaxFormLength = 100;

    /// <summary>The letters (any script; a CJK character counts one) a cleaned form must hold to be sent.</summary>
    public const int MinLetters = 2;

    // A word that, inside a query, is a search operator rather than part of a name.
    private static readonly string[] OperatorWords = ["OR", "AND"];
    private static readonly string[] OperatorPrefixes = ["site:", "inurl:", "intitle:", "filetype:"];

    // Quotes removed from a name form: ASCII, typographic and guillemets. CJK corner brackets (「」『』) are kept: they quote
    // nothing in a search query and are part of how a name may be written.
    private const string Quotes = "\"'`“”„‟‘’‚‛″‶〝〞〟«»‹›";

    /// <summary>Taiwan's keyword lists, in the order they are combined; another country profile passes its own.</summary>
    public static readonly IReadOnlyList<KeywordList> Taiwan =
    [
        new("OFFENCES", ["詐欺", "洗錢", "貪污", "賄賂", "背信"]),
        new("PROCEDURE", ["起訴", "判決", "通緝", "羈押", "地檢署"]),
        new("REGULATORY", ["裁罰", "警示", "撤照", "停業"], LegalPersonOnly: true),
    ];

    // Simplified → traditional by OpenCC's one-to-one table alone (Normalization/Data/hans-hant.txt): a search form, never a
    // comparison key (the name key's fold also merges controlled variants such as 鍾/鐘, which a query must not).
    private static readonly Lazy<Dictionary<int, int>> HansHant = new(() =>
        EmbeddedTables.Lines("hans-hant.txt").Select(l => l.EnumerateRunes().ToArray()).ToDictionary(r => r[0].Value, r => r[1].Value));

    /// <summary>
    /// The name forms queried, in order: each usable name as written and cleaned (<see cref="Clean"/>; a placeholder, a masked
    /// name and a document number are not names, NameComparison.IsName and CjkText.IsMasked) that is not Latin script, then the
    /// Traditional form of each of those that differs, then at most <see cref="MaxRomanisations"/> Latin-script names (the
    /// romanisations); distinct.
    /// </summary>
    public static IReadOnlyList<string> NameForms(IEnumerable<string> names)
    {
        var usable = names.Select(Clean)
            .Where(n => NameComparison.IsName(n) && !CjkText.IsMasked(n) && !NameComparison.HasMask(n)).Distinct(StringComparer.Ordinal).ToList();
        var written = usable.Where(n => !IsLatin(n)).ToList();
        return [.. written.Concat(written.Select(Traditional)).Concat(usable.Where(IsLatin).Take(MaxRomanisations)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The queries of one subject: each name form (<see cref="NameForms"/>) with each keyword list in order (a list for legal
    /// persons only when <paramref name="legalPerson"/>), form by form, the first <paramref name="maxQueries"/> kept. A kept query
    /// whose form <see cref="Refused"/> is FORM_REFUSED, else one whose form holds more than <see cref="MaxDigits"/> digits in
    /// total is TOO_MANY_DIGITS: recorded, not sent, not rewritten, not replaced. The keyword lists are fixed text, not cleaned.
    /// </summary>
    public static IReadOnlyList<SearchQuery> Build(IEnumerable<string> names, bool legalPerson, int maxQueries, IReadOnlyList<KeywordList>? lists = null)
    {
        var used = (lists ?? Taiwan).Where(l => legalPerson || !l.LegalPersonOnly).ToList();
        return [.. NameForms(names).SelectMany(form => used.Select(list => (Form: form, list))).Take(Math.Max(0, maxQueries))
            .Select(q => new SearchQuery(Text(q.Form, q.list), q.list.Name,
                Refused(q.Form) ? SearchQueryOutcome.FormRefused
                : Digits(q.Form) > MaxDigits ? SearchQueryOutcome.TooManyDigits
                : SearchQueryOutcome.Sent))];
    }

    /// <summary>One query: the form quoted, then the list's words joined by OR in parentheses.</summary>
    public static string Text(string form, KeywordList list) => $"\"{form}\" ({string.Join(" OR ", list.Words)})";

    /// <summary>
    /// A name as a query form: orphan surrogates, format characters (zero-width, bidi marks and overrides, soft hyphen, BOM),
    /// unassigned and private-use code points removed; then NFKC; quotes (<see cref="Quotes"/>), the backslash, the pipe,
    /// control and line-break characters removed; each run of white space one space; the ends trimmed.
    /// </summary>
    public static string Clean(string name)
    {
        var visible = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length;)
        {
            if (Rune.DecodeFromUtf16(name.AsSpan(i), out var r, out var used) != System.Buffers.OperationStatus.Done) { i++; continue; }
            i += used;
            if (Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse))
                visible.Append(r.ToString());
        }
        var kept = new StringBuilder(visible.Length);
        foreach (var c in TextFolding.Nfkc(visible.ToString()))
            if (!Quotes.Contains(c, StringComparison.Ordinal) && c is not ('\\' or '|') && !char.IsControl(c) && !TextCharacters.IsLineBreak(c)) kept.Append(c);
        return TextSpacing.CollapseWhiteSpace(kept.ToString());
    }

    /// <summary>Whether a cleaned form is not sent as it stands: longer than <see cref="MaxFormLength"/>, holding fewer than
    /// <see cref="MinLetters"/> letters, or holding a search operator as a word (OR, AND, a word starting with a minus; site:,
    /// inurl:, intitle:, filetype: at a word's start after any leading characters that are not letters, such as 「) or a
    /// parenthesis.</summary>
    public static bool Refused(string form) =>
        form.Length > MaxFormLength || form.EnumerateRunes().Count(Rune.IsLetter) < MinLetters
        || form.Contains('(', StringComparison.Ordinal) || form.Contains(')', StringComparison.Ordinal)
        || form.Split(' ').Any(w => OperatorWords.Contains(w, StringComparer.Ordinal) || (w.Length > 1 && w[0] == '-')
            || OperatorPrefixes.Any(p => w[w.TakeWhile(c => !char.IsLetter(c)).Count()..].StartsWith(p, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The digits in a form, any Unicode decimal digit, wherever they stand.</summary>
    public static int Digits(string form) => form.EnumerateRunes().Count(TextCharacters.IsDecimalDigit);

    private static string Traditional(string name)
    {
        var s = new StringBuilder(name.Length);
        foreach (var r in name.EnumerateRunes()) s.Append((HansHant.Value.TryGetValue(r.Value, out var t) ? new Rune(t) : r).ToString());
        return s.ToString();
    }

    // Latin script: every letter is below U+0250 (Basic Latin to Latin Extended-B).
    private static bool IsLatin(string name) => name.Any(char.IsLetter) && name.Where(char.IsLetter).All(c => c < 'ɐ');
}

/// <summary>The search results' filter: the page-URL rules, the host allowlist, and one result per canonical URL.</summary>
public static class SearchFilter
{
    /// <summary>
    /// An allowlist entry as matched: lower case, an international name as punycode (IDN with STD3 rules: letters, digits and
    /// hyphens only), a trailing dot dropped. "example.com" allows that host only; ".example.com" allows every host under it,
    /// not example.com itself. Null when it is no host name: an IP literal, an empty label, a label over 63 characters, a name
    /// over 253; or a suffix entry with one label (".com") or on <see cref="PublicSuffixes"/>.
    /// </summary>
    public static string? Entry(string entry)
    {
        var e = entry.Trim().TrimEnd('.');
        var suffix = e.StartsWith('.');
        var host = suffix ? e[1..] : e;
        if (host.Length == 0 || System.Net.IPAddress.TryParse(host, out _)) return null;
        string ascii;
        try
        {
            ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return null;
        }
        var labels = ascii.Split('.');
        if (ascii.Length > 253 || labels.Any(l => l.Length is 0 or > 63) || System.Net.IPAddress.TryParse(ascii, out _)) return null;
        if (suffix && (labels.Length < 2 || PublicSuffixes.Contains("." + ascii, StringComparer.Ordinal))) return null;
        return (suffix ? "." : "") + ascii;
    }

    /// <summary>Generic two-label public suffixes a leading-dot entry may not be: every company under them would be allowed.
    /// A government suffix such as .gov.tw is allowed as written (*briefing*, external-sources.md#grounding-search-source-3).</summary>
    public static readonly IReadOnlyList<string> PublicSuffixes = [".com.tw", ".co.uk", ".com.cn", ".com.hk", ".co.jp"];

    /// <summary>The characters of a result's title kept.</summary>
    public const int MaxTitleLength = 300;

    /// <summary>
    /// Whether a URL's canonical host (lower case, punycode, <see cref="PageUrl.Read"/>) is allowed by <paramref name="entries"/>
    /// (each as <see cref="Entry"/> gives it): equal to an entry, or under a leading-dot entry; a trailing dot of the host is
    /// dropped. A URL breaking a page-URL rule, or with an IP-literal host, is not. The one test for a result's URL and a found
    /// page's final URL alike.
    /// </summary>
    public static bool Allowed(string url, IReadOnlyCollection<string> entries)
    {
        if (PageUrl.Read(url).Canonical is not { } canonical) return false;
        var uri = new Uri(canonical);
        if (uri.HostNameType is not UriHostNameType.Dns) return false;
        var host = uri.Host.TrimEnd('.');
        return entries.Any(e => e.StartsWith('.') ? host.EndsWith(e, StringComparison.Ordinal) : host == e);
    }

    /// <summary>
    /// Each result of each query, queries in order: the first <see cref="SearchQueries.ResultsPerQuery"/> the provider gave, by
    /// rank, each with its outcome: LINK_UNRESOLVED when the provider could not resolve its link (its reason the rule), else
    /// URL_REFUSED when the URL breaks a page-URL rule (<see cref="PageUrl.Read"/>, the rule given; no URL is one), else NOT_ALLOWED when its canonical host is not allowed, else DUPLICATE_URL when an earlier kept result has its
    /// canonical URL, else KEPT with its page id. A URL is recorded to <see cref="PageUrl.MaxLength"/> characters (a longer one
    /// is refused) and a title to <see cref="MaxTitleLength"/>.
    /// </summary>
    public static IReadOnlyList<SearchResult> Filter(IEnumerable<(int Query, IReadOnlyList<WebSearchResult> Results)> found, IReadOnlyCollection<string> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<SearchResult>();
        foreach (var (query, list) in found)
            foreach (var r in list.Take(SearchQueries.ResultsPerQuery).OrderBy(r => r.Rank))
            {
                // A link the provider could not resolve carries no URL and its own reason: LINK_UNRESOLVED.
                var (canonical, broken) = r.Unresolved is null ? PageUrl.Read(r.Url) : (null, r.Unresolved);
                var result = new SearchResult(query, r.Rank, r.Url is null ? null : Cap(r.Url, PageUrl.MaxLength), r.Title is null ? null : Cap(r.Title, MaxTitleLength),
                    r.Unresolved is null ? SearchResultOutcome.UrlRefused : SearchResultOutcome.LinkUnresolved, broken);
                results.Add(canonical is null ? result
                    : !Allowed(canonical, entries) ? result with { Outcome = SearchResultOutcome.NotAllowed, Rule = null }
                    : !seen.Add(canonical) ? result with { Outcome = SearchResultOutcome.DuplicateUrl, Rule = null }
                    : result with { Outcome = SearchResultOutcome.Kept, Rule = null, PageId = PageUrl.PageId(canonical) });
            }
        return results;
    }

    /// <summary>The canonical URL of a KEPT result.</summary>
    public static string Canonical(SearchResult kept) => PageUrl.Read(kept.Url).Canonical!;

    // The first max characters, one fewer where the cut would split a surrogate pair.
    private static string Cap(string s, int max) => s.Length <= max ? s : s[..(char.IsHighSurrogate(s[max - 1]) ? max - 1 : max)];
}

/// <summary>
/// The gate a page found by the grounding search passes before the Case reads it (external-sources.md#grounding-search-source-3).
/// A page whose final URL, after its redirects, is on a host not allowed is not read into the Case. Unlike a received URL, a
/// found page judged NOT_NEGATIVE is not either; a page judged negative, UNANSWERED or not judged (no judge on the host) is,
/// the missing judgment shown: an unread adverse page is the costlier miss.
/// </summary>
public static class FoundPages
{
    /// <summary>What a settled page (READ, REFUSED or FAILED) gives the Case, its final URL tested by <see cref="SearchFilter.Allowed"/>.</summary>
    public static FoundPageUse Use(PageRecord page, IReadOnlyCollection<string> entries) => page switch
    {
        { Status: not PageStatus.Read } => FoundPageUse.PageNotRead,
        _ when !SearchFilter.Allowed(page.FinalUrl ?? page.Url, entries) => FoundPageUse.PageOffAllowlist,
        { Judgment: { Status: PageJudgmentStatus.Judged, Tier: PageTier.NotNegative } } => FoundPageUse.JudgedNotNegative,
        _ => FoundPageUse.Pinned,
    };

    /// <summary>The result with its page's status, judgment and use. A PENDING page has no use while the run may wait
    /// (<paramref name="waitOver"/> false) and is PAGE_NOT_SETTLED once it may not.</summary>
    public static SearchResult Settle(SearchResult result, PageRecord page, IReadOnlyCollection<string> entries, bool waitOver) => result with
    {
        PageStatus = page.Status,
        JudgmentStatus = page.Judgment?.Status,
        Tier = page.Judgment?.Tier,
        Use = page.Status != PageStatus.Pending ? Use(page, entries) : waitOver ? FoundPageUse.PageNotSettled : null,
    };
}
