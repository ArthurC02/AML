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
    public const int MaxTitleLength = 300;

    /// <summary>One over the longest page URL: a longer one breaks the page-URL rules either way.</summary>
    public const int MaxUrlLength = PageUrl.MaxLength + 1;

    /// <summary>One query's results in rank order, each with what the allowlist and the page-URL rules make of it.</summary>
    public static IReadOnlyList<FoundResult> Judge(IEnumerable<WebSearchResult> found, IReadOnlyCollection<string> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<FoundResult>();
        foreach (var r in found.OrderBy(r => r.Rank)) results.Add(Judged(r, entries, seen));
        return results;
    }

    /// <param name="seen">The canonical URLs kept so far: a later result for one of them is a duplicate.</param>
    private static FoundResult Judged(WebSearchResult r, IReadOnlyCollection<string> entries, HashSet<string> seen)
    {
        var result = new FoundResult(r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, MaxUrlLength), r.Title is null ? null : TextCharacters.Head(r.Title, MaxTitleLength),
            r.Unresolved, SearchResultOutcome.LinkUnresolved);
        return r.Unresolved is not null ? result
            : PageUrl.Read(r.Url).Canonical is not { } canonical ? result with { Outcome = SearchResultOutcome.UrlRefused }
            : !PageHosts.Allowed(canonical, entries) ? result with { Outcome = SearchResultOutcome.NotAllowed }
            : !seen.Add(canonical) ? result with { Outcome = SearchResultOutcome.DuplicateUrl }
            : result with { Outcome = SearchResultOutcome.Kept, PageId = PageId.Of(canonical) };
    }

    /// <summary>A run's results with those of one more query: a page an earlier query kept is a duplicate in a later one.</summary>
    public static IReadOnlyList<SearchResult> Joined(IReadOnlyList<SearchResult> earlier, int query, IReadOnlyList<FoundResult> found)
    {
        var kept = earlier.Select(r => r.PageId).OfType<PageId>().ToHashSet();
        return [.. earlier, .. found.Select(r => Recorded(query, r, twice: r.PageId is { } id && kept.Contains(id)))];
    }

    private static SearchResult Recorded(int query, FoundResult r, bool twice)
    {
        return new SearchResult(query, r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, PageUrl.MaxLength), r.Title,
            twice ? SearchResultOutcome.DuplicateUrl : r.Outcome,
            r.Outcome == SearchResultOutcome.UrlRefused ? PageUrl.Read(r.Url).Broken : r.Unresolved, twice ? null : r.PageId);
    }
}

/// <summary>A page judged UNANSWERED or not judged is read: an unread adverse page is the costlier miss.</summary>
public static class FoundPages
{
    public static PageOutcome Use(PageRecord page, IReadOnlyCollection<string> entries) => page switch
    {
        { Status: not PageStatus.Read } => PageOutcome.PageNotRead,
        _ when !PageHosts.Allowed(page.FinalUrl ?? page.Url, entries) => PageOutcome.PageOffAllowlist,
        { Judgment: { Status: PageJudgmentStatus.Judged, Tier: PageTier.NotNegative } } => PageOutcome.JudgedNotNegative,
        _ => PageOutcome.Pinned,
    };

    /// <summary>Page null: no page has the id, so it is past the transient bound. It was not read, and has no status to give.</summary>
    public static SearchResult Settle(SearchResult result, PageRecord? page, IReadOnlyCollection<string> entries) => result with
    {
        PageStatus = page?.Status,
        JudgmentStatus = page?.Judgment?.Status,
        Tier = page?.Judgment?.Tier,
        Use = page is null ? PageOutcome.PageNotRead : Use(page, entries),
    };

    /// <summary>The pages of a settled run that should have been read and were not, each once: the run must not look as if it had found
    /// nothing. One another query submitted counts by what became of it there.</summary>
    public static int NotRead(IReadOnlyList<SearchResult> results)
    {
        var kept = results.Select(r => r.PageId).OfType<PageId>().ToHashSet();
        return results.Count(r => r.Use is PageOutcome.PageNotRead or PageOutcome.PageNotSettled)
            + results.Where(r => r.Outcome == SearchResultOutcome.NotSubmitted).Select(r => PageId.Of(PageUrl.Read(r.Url).Canonical!)).Distinct().Count(id => !kept.Contains(id));
    }

    /// <summary>Still PENDING once the run may wait no longer.</summary>
    public static SearchResult NotSettled(SearchResult result) => result with { PageStatus = PageStatus.Pending, Use = PageOutcome.PageNotSettled };
}
