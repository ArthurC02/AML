using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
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

    public static IReadOnlyList<KeywordList> ListsFor(bool legalPerson, IReadOnlyList<KeywordList>? lists = null) => [.. (lists ?? Taiwan).Where(l => legalPerson || !l.LegalPersonOnly)];

    public static IReadOnlyList<SearchQuery> Build(IEnumerable<string> names, IReadOnlyList<KeywordList> lists, int maxQueries) =>
        [.. NameForms(names).SelectMany(form => lists.Select(list => (Form: form, list))).Take(Math.Max(0, maxQueries))
            .Select(q => new SearchQuery(Text(q.Form, q.list), q.list.Name, OutcomeOf(q.Form)))];

    private static SearchQueryOutcome OutcomeOf(string form)
    {
        if (Refused(form)) return SearchQueryOutcome.FormRefused;
        return Digits(form) > MaxDigits ? SearchQueryOutcome.TooManyDigits : SearchQueryOutcome.Sent;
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
        if (r.Unresolved is not null) return result;
        if (PageUrl.Read(r.Url).Canonical is not { } canonical) return result with { Outcome = SearchResultOutcome.UrlRefused };
        if (!PageHosts.Allowed(canonical, entries)) return result with { Outcome = SearchResultOutcome.NotAllowed };
        if (!seen.Add(canonical)) return result with { Outcome = SearchResultOutcome.DuplicateUrl };
        return result with { Outcome = SearchResultOutcome.Allowed, DocumentId = DocumentId.Of(canonical) };
    }

    public static IReadOnlyList<SearchResult> Joined(IReadOnlyList<SearchResult> earlier, int query, IReadOnlyList<FoundResult> found)
    {
        var kept = earlier.Select(r => r.DocumentId).OfType<DocumentId>().ToHashSet();
        return [.. earlier, .. found.Select(r => Recorded(query, r, twice: r.DocumentId is { } id && kept.Contains(id)))];
    }

    private static SearchResult Recorded(int query, FoundResult r, bool twice)
    {
        return new SearchResult(query, r.Rank, r.Url is null ? null : TextCharacters.Head(r.Url, PageUrl.MaxLength), r.Title,
            twice ? SearchResultOutcome.DuplicateUrl : r.Outcome,
            r.Outcome == SearchResultOutcome.UrlRefused ? PageUrl.Read(r.Url).Broken : r.Unresolved, twice ? null : r.DocumentId);
    }
}

public static class FoundPages
{
    public static DocumentOutcome Use(DocumentRecord document, IReadOnlyCollection<string> entries) => document switch
    {
        { Status: not DocumentStatus.Read } => DocumentOutcome.DocumentNotRead,
        _ when !PageHosts.Allowed(document.FinalUrl ?? document.Url, entries) => DocumentOutcome.PageOffAllowlist,
        { PageJudgment: { Status: PageJudgmentStatus.Judged, Tier: PageTier.NotNegative } } => DocumentOutcome.JudgedNotNegative,
        _ => DocumentOutcome.Pinned,
    };

    public static SearchResult Settle(SearchResult result, DocumentRecord? document, IReadOnlyCollection<string> entries) => result with
    {
        DocumentStatus = document?.Status,
        JudgmentStatus = document?.PageJudgment?.Status,
        Tier = document?.PageJudgment?.Tier,
        Use = document is null ? DocumentOutcome.DocumentNotRead : Use(document, entries),
    };

    public static int NotRead(IReadOnlyList<SearchResult> results)
    {
        var kept = results.Select(r => r.DocumentId).OfType<DocumentId>().ToHashSet();
        return results.Count(r => r.Use is DocumentOutcome.DocumentNotRead or DocumentOutcome.DocumentNotSettled)
            + results.Where(r => r.Outcome == SearchResultOutcome.NotSubmitted).Select(r => DocumentId.Of(PageUrl.Read(r.Url).Canonical!)).Distinct().Count(id => !kept.Contains(id));
    }

    public static SearchResult NotSettled(SearchResult result) => result with { DocumentStatus = DocumentStatus.Pending, Use = DocumentOutcome.DocumentNotSettled };
}
