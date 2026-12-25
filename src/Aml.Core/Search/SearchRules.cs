using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.Search;

public static class SearchQueries
{
    public const int ResultsPerQuery = 10;

    public const int MaxRomanisations = 2;

    public const int MaxDigits = 3;

    public const int MaxFormLength = 100;

    public const int MinLetters = 2;

    private static readonly string[] OperatorWords = ["OR", "AND"];
    private static readonly string[] OperatorPrefixes = ["site:", "inurl:", "intitle:", "filetype:"];

    private const string Quotes = "\"'`“”„‟‘’‚‛″‶〝〞〟«»‹›";

    public static readonly IReadOnlyList<KeywordList> Taiwan =
    [
        new("OFFENCES", ["詐欺", "洗錢", "貪污", "賄賂", "背信"]),
        new("PROCEDURE", ["起訴", "判決", "通緝", "羈押", "地檢署"]),
        new("REGULATORY", ["裁罰", "警示", "撤照", "停業"], LegalPersonOnly: true),
    ];

    private static readonly Lazy<Dictionary<int, int>> HansHant = new(() =>
        EmbeddedTables.Lines("hans-hant.txt").Select(l => l.EnumerateRunes().ToArray()).ToDictionary(r => r[0].Value, r => r[1].Value));

    public static IReadOnlyList<string> NameForms(IEnumerable<string> names)
    {
        var usable = names.Select(Clean)
            .Where(n => NameComparison.IsName(n) && !CjkText.IsMasked(n) && !NameComparison.HasMask(n)).Distinct(StringComparer.Ordinal).ToList();
        var written = usable.Where(n => !IsLatin(n)).ToList();
        return [.. written.Concat(written.Select(Traditional)).Concat(usable.Where(IsLatin).Take(MaxRomanisations)).Distinct(StringComparer.Ordinal)];
    }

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

    private static bool IsLatin(string name) => name.Any(char.IsLetter) && name.Where(char.IsLetter).All(c => c < 'ɐ');
}

public static class SearchFilter
{
    public const int MaxTitleLength = 300;

    public const int MaxUrlLength = PageUrl.MaxLength + 1;

    public static IReadOnlyList<FoundResult> Judge(IEnumerable<WebSearchResult> found, IReadOnlyCollection<string> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<FoundResult>();
        foreach (var r in found.OrderBy(r => r.Rank)) results.Add(Judged(r, entries, seen));
        return results;
    }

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

public static class FoundPages
{
    public static PageOutcome Use(PageRecord page, IReadOnlyCollection<string> entries) => page switch
    {
        { Status: not PageStatus.Read } => PageOutcome.PageNotRead,
        _ when !PageHosts.Allowed(page.FinalUrl ?? page.Url, entries) => PageOutcome.PageOffAllowlist,
        { Judgment: { Status: PageJudgmentStatus.Judged, Tier: PageTier.NotNegative } } => PageOutcome.JudgedNotNegative,
        _ => PageOutcome.Pinned,
    };

    public static SearchResult Settle(SearchResult result, PageRecord? page, IReadOnlyCollection<string> entries) => result with
    {
        PageStatus = page?.Status,
        JudgmentStatus = page?.Judgment?.Status,
        Tier = page?.Judgment?.Tier,
        Use = page is null ? PageOutcome.PageNotRead : Use(page, entries),
    };

    public static int NotRead(IReadOnlyList<SearchResult> results)
    {
        var kept = results.Select(r => r.PageId).OfType<PageId>().ToHashSet();
        return results.Count(r => r.Use is PageOutcome.PageNotRead or PageOutcome.PageNotSettled)
            + results.Where(r => r.Outcome == SearchResultOutcome.NotSubmitted).Select(r => PageId.Of(PageUrl.Read(r.Url).Canonical!)).Distinct().Count(id => !kept.Contains(id));
    }

    public static SearchResult NotSettled(SearchResult result) => result with { PageStatus = PageStatus.Pending, Use = PageOutcome.PageNotSettled };
}
