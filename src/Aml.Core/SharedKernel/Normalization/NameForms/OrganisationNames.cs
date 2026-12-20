
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

/// <summary>The words and numbers of docs/feature/identity-adjudication.md#organisation-name-comparison, kept apart from the rules.</summary>
public static class OrganisationNameWords
{
    public static readonly IReadOnlyList<string> BranchMarkers = ["分公司", "分行", "分社", "分店", "分處", "分部", "營業處", "營業部", "辦事處", "支行", "支公司"];

    /// <summary>A branch tail after one of these is cut whole.</summary>
    public static readonly IReadOnlyList<string> HeadOfficeWords = ["公司", "銀行", "證券", "票券", "保險", "人壽", "合作社", "農會", "漁會"];

    /// <summary>Trade words (銀行, 人壽, 證券, 集團, 控股) are deliberately not legal forms.</summary>
    public static readonly IReadOnlyList<string> LegalForms = ["股份有限公司", "有限公司", "無限公司", "兩合公司", "有限合夥", "公司"];

    public static readonly IReadOnlyList<string> LatinLegalFormWords =
    [
        "CO", "COMPANY", "LTD", "LIMITED", "INC", "INCORPORATED", "CORP", "CORPORATION", "LLC", "PLC", "LLP", "LP", "GMBH", "AG", "SA", "ASA", "AB", "AS",
        "OY", "NV", "BV", "SARL", "SAS", "SPA", "SRL", "PTE", "PTY", "SDN", "BHD", "KK",
    ];

    public static readonly IReadOnlyList<char> WordSeparators = ['.', ',', '&', '-', '/', '(', ')', '．', '，', '＆', '－', '／', '（', '）'];

    public const int MaxBranchTail = 12;

    public const int MinStem = 2;

    /// <summary>A short stem is often another firm's: review priority LOW, and never a key of the list search's stem route.</summary>
    public const int ShortStemBelow = 4;
}

public static class OrganisationNames
{
    private static readonly string[] Markers = Keyed(OrganisationNameWords.BranchMarkers);
    private static readonly string[] Heads = Keyed(OrganisationNameWords.HeadOfficeWords);
    private static readonly string[] Forms = Keyed(OrganisationNameWords.LegalForms);

    // Longest first.
    private static string[] Keyed(IEnumerable<string> words) => [.. words.Select(w => Key(w)!).OrderByDescending(w => w.Length)];

    /// <summary>Null for a blank or masked name.</summary>
    public static string? Key(string name) => NameComparison.ExactKeys(name).FirstOrDefault();

    private static readonly HashSet<string> LatinForms = [.. OrganisationNameWords.LatinLegalFormWords];
    private static readonly char[] Separators = [.. OrganisationNameWords.WordSeparators];

    public static string? Stem(string name) =>
        Key(name) is null ? null : Key(WithoutLatinLegalForms(name)) is { } key ? WithoutLegalForm(WithoutBranch(key)) : null;

    // Never drops the last word.
    private static string WithoutLatinLegalForms(string name)
    {
        var words = NameComparison.Words<WordSeparator>(name);
        var keep = words.Count;
        while (keep > 1 && LatinForms.Contains(TextFolding.Nfkc(words[keep - 1]).ToUpperInvariant())) keep--;
        return string.Join(' ', words.Take(keep));
    }

    private readonly struct WordSeparator : IWordSeparator
    {
        public static bool IsSeparator(char c) => char.IsWhiteSpace(c) || Array.IndexOf(Separators, c) >= 0;
    }

    // A tail of 1 to MaxBranchTail characters ending in a marker, after a head-office word: the whole tail; else the marker alone.
    private static string WithoutBranch(string key)
    {
        if (Markers.FirstOrDefault(m => key.Length > m.Length && key.EndsWith(m, StringComparison.Ordinal)) is not { } marker) return key;
        var tail = BranchTailAfterHeadOffice(key);
        return tail > 0 ? key[..^tail] : key[..^marker.Length];
    }

    // The shortest such tail; 0 when no head-office word comes before one.
    private static int BranchTailAfterHeadOffice(string key) =>
        Enumerable.Range(1, Math.Min(OrganisationNameWords.MaxBranchTail, key.Length - 1))
            .FirstOrDefault(tail => Heads.Any(h => key.AsSpan(0, key.Length - tail).EndsWith(h, StringComparison.Ordinal)));

    // Removed only if it leaves something.
    private static string WithoutLegalForm(string key) =>
        Forms.FirstOrDefault(f => key.EndsWith(f, StringComparison.Ordinal)) is { } form && key.Length > form.Length ? key[..^form.Length] : key;

    /// <summary>The one place the levels are decided; a translated name is not compared (CROSS_SCRIPT).</summary>
    public static OrganisationNameComparison Compare(IEnumerable<string> subject, IEnumerable<string> profile)
    {
        var (sn, pn) = (subject.Where(n => Key(n) is not null).ToList(), profile.Where(n => Key(n) is not null).ToList());
        if (sn.Count == 0) return new(OrganisationNameLevel.SubjectUnnamed);
        if (pn.Count == 0) return new(OrganisationNameLevel.ProfileUnnamed);
        var pairs = sn.SelectMany(_ => pn, (s, p) => (s, p)).Where(x => CjkText.HasCjk(x.s) == CjkText.HasCjk(x.p)).ToList();
        if (pairs.Count == 0) return new(OrganisationNameLevel.CrossScript);
        if (pairs.FirstOrDefault(x => Key(x.s) == Key(x.p)) is { s: not null } full) return new(OrganisationNameLevel.Full, null, full.s, full.p);
        var stems = pairs.Select(x => (x.s, x.p, Stem: Stem(x.s))).Where(x => x.Stem is { Length: >= OrganisationNameWords.MinStem } && x.Stem == Stem(x.p)).ToList();
        if (stems.Count == 0) return new(OrganisationNameLevel.Different);
        var best = stems.MaxBy(x => x.Stem!.Length);
        var length = best.Stem!.Length;
        return new(length < OrganisationNameWords.ShortStemBelow ? OrganisationNameLevel.ShortStem : OrganisationNameLevel.Stem, length, best.s, best.p);
    }
}
