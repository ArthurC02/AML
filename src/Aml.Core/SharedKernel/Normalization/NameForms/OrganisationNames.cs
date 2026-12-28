using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.NameForms;

public static class OrganisationNameWords
{
    public static readonly IReadOnlyList<string> BranchMarkers = ["分公司", "分行", "分社", "分店", "分處", "分部", "營業處", "營業部", "辦事處", "支行", "支公司"];

    public static readonly IReadOnlyList<string> HeadOfficeWords = ["公司", "銀行", "證券", "票券", "保險", "人壽", "合作社", "農會", "漁會"];

    public static readonly IReadOnlyList<string> LegalForms = ["股份有限公司", "有限公司", "無限公司", "兩合公司", "有限合夥", "公司"];

    public static readonly IReadOnlyList<string> ShortForms = ["(股)公司", "（股）公司"];

    public static readonly IReadOnlyList<string> LatinLegalFormWords =
    [
        "CO", "COMPANY", "LTD", "LIMITED", "INC", "INCORPORATED", "CORP", "CORPORATION", "LLC", "PLC", "LLP", "LP", "GMBH", "AG", "SA", "ASA", "AB", "AS",
        "OY", "NV", "BV", "SARL", "SAS", "SPA", "SRL", "PTE", "PTY", "SDN", "BHD", "KK",
    ];

    public static readonly IReadOnlyList<char> WordSeparators = ['.', ',', '&', '-', '/', '(', ')', '．', '，', '＆', '－', '／', '（', '）'];

    public const int MaxBranchTail = 12;

    public const int MinStem = 2;

    public const int ShortStemBelow = 4;
}

public static class OrganisationNames
{
    private static readonly string[] Markers = Keyed(OrganisationNameWords.BranchMarkers);
    private static readonly string[] Heads = Keyed(OrganisationNameWords.HeadOfficeWords);
    private static readonly string[] Forms = Keyed(OrganisationNameWords.LegalForms);
    private static readonly HashSet<string> LatinForms = [.. OrganisationNameWords.LatinLegalFormWords];
    private static readonly char[] Separators = [.. TextCharacters.WhiteSpace, .. OrganisationNameWords.WordSeparators];

    private static string[] Keyed(IEnumerable<string> words) => [.. words.Select(w => Key(w)!).OrderByDescending(w => w.Length)];

    public static string? Key(string name) => NameComparison.ExactKeys(name).FirstOrDefault();

    public static string? Stem(string name)
    {
        if (Key(name) is null) return null;
        return Key(WithoutLatinLegalForms(WithFullForm(name))) is { } key ? WithoutLegalForm(WithoutBranch(key)) : null;
    }

    private static string WithFullForm(string name) => OrganisationNameWords.ShortForms.Aggregate(name, (text, shortened) => text.Replace(shortened, OrganisationNameWords.LegalForms[0], StringComparison.Ordinal));

    private static string WithoutLatinLegalForms(string name)
    {
        var words = name.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        var keep = words.Length;
        while (keep > 1 && LatinForms.Contains(TextFolding.Nfkc(words[keep - 1]).ToUpperInvariant())) keep--;
        return string.Join(' ', words.Take(keep));
    }

    private static string WithoutBranch(string key)
    {
        if (Markers.FirstOrDefault(m => key.Length > m.Length && key.EndsWith(m, StringComparison.Ordinal)) is not { } marker) return key;
        return BranchTailAfterHeadOffice(key) is > 0 and var tail ? key[..^tail] : key[..^marker.Length];
    }

    private static int BranchTailAfterHeadOffice(string key) =>
        Enumerable.Range(1, Math.Min(OrganisationNameWords.MaxBranchTail, key.Length - 1))
            .FirstOrDefault(tail => Heads.Any(h => key.AsSpan(0, key.Length - tail).EndsWith(h, StringComparison.Ordinal)));

    private static string WithoutLegalForm(string key) =>
        Forms.FirstOrDefault(f => key.EndsWith(f, StringComparison.Ordinal)) is { } form && key.Length > form.Length ? key[..^form.Length] : key;

    public static OrganisationNameComparison Compare(IEnumerable<string> subject, IEnumerable<string> profile)
    {
        var s = subject.Where(n => Key(n) is not null).ToList();
        var p = profile.Where(n => Key(n) is not null).ToList();
        var pairs = s.SelectMany(_ => p, (a, b) => (Subject: a, Profile: b)).Where(x => CjkText.HasCjk(x.Subject) == CjkText.HasCjk(x.Profile)).ToList();
        if (s.Count == 0) return new(OrganisationNameLevel.SubjectUnnamed);
        if (p.Count == 0) return new(OrganisationNameLevel.ProfileUnnamed);
        if (pairs.Count == 0) return new(OrganisationNameLevel.CrossScript);
        return pairs.Find(x => Key(x.Subject) == Key(x.Profile)) is { Subject: not null } full
            ? new(OrganisationNameLevel.Full, null, full.Subject, full.Profile) : CompareStems(pairs);
    }

    private static OrganisationNameComparison CompareStems(List<(string Subject, string Profile)> pairs)
    {
        var (stem, subject, profile) = pairs.Select(x => (Stem: Stem(x.Subject), x.Subject, x.Profile))
            .Where(x => x.Stem is { Length: >= OrganisationNameWords.MinStem } && x.Stem == Stem(x.Profile))
            .OrderByDescending(x => x.Stem!.Length).FirstOrDefault();
        if (stem is null) return new(OrganisationNameLevel.Different);
        return new(stem.Length < OrganisationNameWords.ShortStemBelow ? OrganisationNameLevel.ShortStem : OrganisationNameLevel.Stem, stem.Length, subject, profile);
    }
}
