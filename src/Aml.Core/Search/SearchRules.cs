using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.Search;

/// <summary>Nothing but the subject's names enters a query (external-sources.md#grounding-search-source-3).</summary>
public static class SearchQueries
{
    /// <summary>The bank specification's 「搜尋引擎結果前 10 筆」.</summary>
    public const int ResultsPerQuery = 10;

    public const int MaxRomanisations = 2;

    /// <summary>One more digit and the form is not sent (contexts-and-boundaries.md#queries, external-sources.md#grounding-search-source-3).</summary>
    public const int MaxDigits = 3;

    public const int MaxFormLength = 100;

    public const int MinLetters = 2;

    private static readonly string[] OperatorWords = ["OR", "AND"];
    private static readonly string[] OperatorPrefixes = ["site:", "inurl:", "intitle:", "filetype:"];

    // CJK corner brackets (「」『』) are kept: they quote nothing in a query and are part of how a name may be written.
    private const string Quotes = "\"'`“”„‟‘’‚‛″‶〝〞〟«»‹›";

    /// <summary>Another country profile passes its own.</summary>
    public static readonly IReadOnlyList<KeywordList> Taiwan =
    [
        new("OFFENCES", ["詐欺", "洗錢", "貪污", "賄賂", "背信"]),
        new("PROCEDURE", ["起訴", "判決", "通緝", "羈押", "地檢署"]),
        new("REGULATORY", ["裁罰", "警示", "撤照", "停業"], LegalPersonOnly: true),
    ];

    // OpenCC's one-to-one table alone: a search form, never a comparison key (the name key's fold also merges 鍾/鐘, which a query must not).
    private static readonly Lazy<Dictionary<int, int>> HansHant = new(() =>
        EmbeddedTables.Lines("hans-hant.txt").Select(l => l.EnumerateRunes().ToArray()).ToDictionary(r => r[0].Value, r => r[1].Value));

    /// <summary>The names not in Latin script, then their Traditional forms, then a few Latin-script names; distinct.</summary>
    public static IReadOnlyList<string> NameForms(IEnumerable<string> names)
    {
        var usable = names.Select(Clean)
            .Where(n => NameComparison.IsName(n) && !CjkText.IsMasked(n) && !NameComparison.HasMask(n)).Distinct(StringComparer.Ordinal).ToList();
        var written = usable.Where(n => !IsLatin(n)).ToList();
        return [.. written.Concat(written.Select(Traditional)).Concat(usable.Where(IsLatin).Take(MaxRomanisations)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>A refused query is recorded, not sent, not rewritten, not replaced.</summary>
    public static IReadOnlyList<SearchQuery> Build(IEnumerable<string> names, bool legalPerson, int maxQueries, IReadOnlyList<KeywordList>? lists = null)
    {
        var used = (lists ?? Taiwan).Where(l => legalPerson || !l.LegalPersonOnly).ToList();
        return [.. NameForms(names).SelectMany(form => used.Select(list => (Form: form, list))).Take(Math.Max(0, maxQueries))
            .Select(q => new SearchQuery(Text(q.Form, q.list), q.list.Name,
                Refused(q.Form) ? SearchQueryOutcome.FormRefused
                : Digits(q.Form) > MaxDigits ? SearchQueryOutcome.TooManyDigits
                : SearchQueryOutcome.Sent))];
    }

    public static string Text(string form, KeywordList list) => $"\"{form}\" ({string.Join(" OR ", list.Words)})";

    public static string Clean(string name)
    {
        var visible = string.Concat(Decoded(name).Where(x => x.WellFormed && IsVisible(x.Rune)).Select(x => x.Rune.ToString()));
        return TextSpacing.CollapseWhiteSpace(new string(TextFolding.Nfkc(visible).Where(MayStandInQuery).ToArray()));
    }

    // An ill-formed code unit is skipped alone, never replaced.
    private static IEnumerable<(bool WellFormed, Rune Rune)> Decoded(string text)
    {
        for (var i = 0; i < text.Length;)
        {
            var wellFormed = Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var used) == System.Buffers.OperationStatus.Done;
            i += wellFormed ? used : 1;
            yield return (wellFormed, r);
        }
    }

    private static bool IsVisible(Rune r) => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse);

    private static bool MayStandInQuery(char c) => !Quotes.Contains(c, StringComparison.Ordinal) && c is not ('\\' or '|') && !char.IsControl(c) && !TextCharacters.IsLineBreak(c);

    /// <summary>A search operator as a word (an operator prefix after leading non-letters such as 「) or a parenthesis refuses it.</summary>
    public static bool Refused(string form) =>
        form.Length > MaxFormLength || form.EnumerateRunes().Count(Rune.IsLetter) < MinLetters
        || form.Contains('(', StringComparison.Ordinal) || form.Contains(')', StringComparison.Ordinal)
        || form.Split(' ').Any(w => OperatorWords.Contains(w, StringComparer.Ordinal) || (w.Length > 1 && w[0] == '-')
            || OperatorPrefixes.Any(p => w[w.TakeWhile(c => !char.IsLetter(c)).Count()..].StartsWith(p, StringComparison.OrdinalIgnoreCase)));

    public static int Digits(string form) => form.EnumerateRunes().Count(TextCharacters.IsDecimalDigit);

    private static string Traditional(string name)
    {
        var s = new StringBuilder(name.Length);
        foreach (var r in name.EnumerateRunes()) s.Append((HansHant.Value.TryGetValue(r.Value, out var t) ? new Rune(t) : r).ToString());
        return s.ToString();
    }

    // Basic Latin to Latin Extended-B.
    private static bool IsLatin(string name) => name.Any(char.IsLetter) && name.Where(char.IsLetter).All(c => c < 'ɐ');
}

public static class SearchFilter
{
    /// <summary>".example.com" allows every host under it, not example.com itself; null when it is no host name.</summary>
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

    /// <summary>Every company under these would be allowed; a government suffix such as .gov.tw is allowed as written.</summary>
    public static readonly IReadOnlyList<string> PublicSuffixes = [".com.tw", ".co.uk", ".com.cn", ".com.hk", ".co.jp"];

    public const int MaxTitleLength = 300;

    /// <summary>The one test for a result's URL and a found page's final URL alike.</summary>
    public static bool Allowed(string url, IReadOnlyCollection<string> entries)
    {
        if (PageUrl.Read(url).Canonical is not { } canonical) return false;
        var uri = new Uri(canonical);
        if (uri.HostNameType is not UriHostNameType.Dns) return false;
        var host = uri.Host.TrimEnd('.');
        return entries.Any(e => e.StartsWith('.') ? host.EndsWith(e, StringComparison.Ordinal) : host == e);
    }

    public static IReadOnlyList<SearchResult> Filter(IEnumerable<(int Query, IReadOnlyList<WebSearchResult> Results)> found, IReadOnlyCollection<string> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<SearchResult>();
        foreach (var (query, r) in found.SelectMany(f => f.Results.Take(SearchQueries.ResultsPerQuery).OrderBy(r => r.Rank).Select(r => (f.Query, r))))
            results.Add(Judged(query, r, entries, seen));
        return results;
    }

    /// <param name="seen">The canonical URLs kept so far: a later result for one of them is a duplicate.</param>
    private static SearchResult Judged(int query, WebSearchResult r, IReadOnlyCollection<string> entries, HashSet<string> seen)
    {
        var (canonical, broken) = r.Unresolved is null ? PageUrl.Read(r.Url) : (null, r.Unresolved);
        var result = new SearchResult(query, r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, PageUrl.MaxLength), r.Title is null ? null : TextCharacters.Head(r.Title, MaxTitleLength),
            r.Unresolved is null ? SearchResultOutcome.UrlRefused : SearchResultOutcome.LinkUnresolved, broken);
        return canonical is null ? result
            : !Allowed(canonical, entries) ? result with { Outcome = SearchResultOutcome.NotAllowed, Rule = null }
            : !seen.Add(canonical) ? result with { Outcome = SearchResultOutcome.DuplicateUrl, Rule = null }
            : result with { Outcome = SearchResultOutcome.Kept, Rule = null, PageId = PageId.Of(canonical) };
    }

    public static string Canonical(SearchResult kept) => PageUrl.Read(kept.Url).Canonical!;
}

/// <summary>A page judged UNANSWERED or not judged is read: an unread adverse page is the costlier miss.</summary>
public static class FoundPages
{
    public static PageOutcome Use(PageRecord page, IReadOnlyCollection<string> entries) => page switch
    {
        { Status: not PageStatus.Read } => PageOutcome.PageNotRead,
        _ when !SearchFilter.Allowed(page.FinalUrl ?? page.Url, entries) => PageOutcome.PageOffAllowlist,
        { Judgment: { Status: PageJudgmentStatus.Judged, Tier: PageTier.NotNegative } } => PageOutcome.JudgedNotNegative,
        _ => PageOutcome.Pinned,
    };

    /// <summary>A PENDING page has no use while the run may wait, and is PAGE_NOT_SETTLED once it may not.</summary>
    public static SearchResult Settle(SearchResult result, PageRecord page, IReadOnlyCollection<string> entries, bool waitOver) => result with
    {
        PageStatus = page.Status,
        JudgmentStatus = page.Judgment?.Status,
        Tier = page.Judgment?.Tier,
        Use = page.Status != PageStatus.Pending ? Use(page, entries) : waitOver ? PageOutcome.PageNotSettled : null,
    };
}
