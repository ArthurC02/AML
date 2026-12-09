using Aml.Core.Shared;

namespace Aml.Core.Normalization;

/// <summary>The words and numbers of the organisation name comparison (identity-adjudication.md#organisation-name-comparison);
/// the rules that use them are <see cref="OrganisationNames"/>.</summary>
public static class OrganisationNameWords
{
    /// <summary>A branch office's ending.</summary>
    public static readonly IReadOnlyList<string> BranchMarkers = ["分公司", "分行", "分社", "分店", "分處", "分部", "營業處", "營業部", "辦事處", "支行", "支公司"];

    /// <summary>A head office's word: a branch tail after one of these is cut whole.</summary>
    public static readonly IReadOnlyList<string> HeadOfficeWords = ["公司", "銀行", "證券", "票券", "保險", "人壽", "合作社", "農會", "漁會"];

    /// <summary>Chinese legal-form suffixes, on the key: one is removed, the longest that ends the name. Trade words (銀行, 人壽,
    /// 證券, 集團, 控股) are not legal forms.</summary>
    public static readonly IReadOnlyList<string> LegalForms = ["股份有限公司", "有限公司", "無限公司", "兩合公司", "有限合夥", "公司"];

    /// <summary>Latin legal-form words, compared upper case: the trailing run of them is dropped from the name as written.</summary>
    public static readonly IReadOnlyList<string> LatinLegalFormWords =
    [
        "CO", "COMPANY", "LTD", "LIMITED", "INC", "INCORPORATED", "CORP", "CORPORATION", "LLC", "PLC", "LLP", "LP", "GMBH", "AG", "SA", "ASA", "AB", "AS",
        "OY", "NV", "BV", "SARL", "SAS", "SPA", "SRL", "PTE", "PTY", "SDN", "BHD", "KK",
    ];

    /// <summary>What separates the words of a name besides white space: . , &amp; - / ( ) and their full-width forms.</summary>
    public static readonly IReadOnlyList<char> WordSeparators = ['.', ',', '&', '-', '/', '(', ')', '．', '，', '＆', '－', '／', '（', '）'];

    /// <summary>The longest branch tail after a head-office word that is cut whole.</summary>
    public const int MaxBranchTail = 12;

    /// <summary>The shortest stem that can agree.</summary>
    public const int MinStem = 2;

    /// <summary>A stem agreement shorter than this is a short one (SHORT_STEM, ORG_NAME_STEM_SHORT: review priority LOW, and
    /// never a key of the list search's stem route), since a short stem is often another firm's
    /// (identity-adjudication.md#organisation-name-comparison).</summary>
    public const int ShortStemBelow = 4;
}

/// <summary>
/// The organisation name comparison (identity-adjudication.md#organisation-name-comparison): the key a name is compared by
/// for equality, and its stem: the name without its trailing Latin legal-form words, keyed, without a branch part and one
/// Chinese legal-form suffix.
/// </summary>
public static class OrganisationNames
{
    private static readonly string[] Markers = Keyed(OrganisationNameWords.BranchMarkers);
    private static readonly string[] Heads = Keyed(OrganisationNameWords.HeadOfficeWords);
    private static readonly string[] Forms = Keyed(OrganisationNameWords.LegalForms);

    // The words in key form (variants folded as a name's are), longest first.
    private static string[] Keyed(IEnumerable<string> words) => [.. words.Select(w => Key(w)!).OrderByDescending(w => w.Length)];

    /// <summary>The key two names are EXACT by (<see cref="NameComparison.ExactKeys"/>, in source order); null for a name with
    /// no key (blank, or masked).</summary>
    public static string? Key(string name) => NameComparison.ExactKeys(name).FirstOrDefault();

    private static readonly HashSet<string> LatinForms = [.. OrganisationNameWords.LatinLegalFormWords];
    private static readonly char[] Separators = [.. OrganisationNameWords.WordSeparators];

    /// <summary>The name without its trailing run of Latin legal-form words (never its last word), keyed; then without a
    /// trailing branch part and one Chinese legal-form suffix. Null when the name has no key.</summary>
    public static string? Stem(string name) =>
        Key(name) is null ? null : Key(WithoutLatinLegalForms(name)) is { } key ? WithoutLegalForm(WithoutBranch(key)) : null;

    // The words of the name as written, split on white space and the separators; the trailing legal-form words dropped.
    private static string WithoutLatinLegalForms(string name)
    {
        var words = new List<string>();
        var start = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            if (i < name.Length && !char.IsWhiteSpace(name[i]) && Array.IndexOf(Separators, name[i]) < 0) continue;
            if (i > start) words.Add(name[start..i]);
            start = i + 1;
        }
        var keep = words.Count;
        while (keep > 1 && LatinForms.Contains(TextFolding.Nfkc(words[keep - 1]).ToUpperInvariant())) keep--;
        return string.Join(' ', words.Take(keep));
    }

    // A tail of 1 to MaxBranchTail characters ending in a marker, after a head-office word: the whole tail; else the marker alone.
    private static string WithoutBranch(string key)
    {
        if (Markers.FirstOrDefault(m => key.Length > m.Length && key.EndsWith(m, StringComparison.Ordinal)) is not { } marker) return key;
        for (var tail = 1; tail <= Math.Min(OrganisationNameWords.MaxBranchTail, key.Length - 1); tail++)
            if (Heads.Any(h => key.AsSpan(0, key.Length - tail).EndsWith(h, StringComparison.Ordinal)))
                return key[..^tail];
        return key[..^marker.Length];
    }

    // The longest Chinese suffix that ends the key decides; it is removed only if it leaves something.
    private static string WithoutLegalForm(string key) =>
        Forms.FirstOrDefault(f => key.EndsWith(f, StringComparison.Ordinal)) is { } form && key.Length > form.Length ? key[..^form.Length] : key;

    /// <summary>
    /// The one place the levels are decided: SUBJECT_UNNAMED or PROFILE_UNNAMED when a side has no name with a key (blank or
    /// masked: never an agreement); CROSS_SCRIPT when no name of one side shares a script with a name of the other (Chinese
    /// characters or not, <see cref="CjkText.HasCjk"/>: a translated name is not compared); FULL when some pair of keys of
    /// the names as written is equal; else STEM, or SHORT_STEM
    /// under <see cref="OrganisationNameWords.ShortStemBelow"/> characters, with the longest agreeing stem's length, when some
    /// pair of stems is equal and at least <see cref="OrganisationNameWords.MinStem"/> long; else DIFFERENT. The forms are
    /// the first agreeing pair in source order (for a stem, of the longest stem).
    /// </summary>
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
