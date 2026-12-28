namespace Aml.MatchEval;

internal static partial class SearchMeasure
{
    // Leave the official entry unchanged. Only generate a transliteration when every character has
    // an independent spelling in the experiment's table. Each kind is counted once per target.
    internal static IEnumerable<(string Kind, string Query, string[] HeldNames)> Perturbations(IReadOnlyList<string> names, Random random)
    {
        var held = names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToArray();
        if (held.Length == 0) yield break;
        yield return ("same name", held[0], held);
        if (held.Length > 1) yield return ("alias only", held[1], held);

        foreach (var variant in LatinVariants(held, random)) yield return variant;
        foreach (var variant in HanVariants(held, random)) yield return variant;
    }

    private static IEnumerable<(string, string, string[])> LatinVariants(string[] held, Random random)
    {
        var latin = held.FirstOrDefault(n => n.Any(char.IsAsciiLetter));
        if (latin is null) yield break;
        yield return ("width/case: full-width Latin", Full(latin.ToUpperInvariant()), held);
        yield return ("width/case: lower case", latin.ToLowerInvariant(), held);
        var words = latin.Split([' ', ',', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1)
        {
            yield return ("width/case: extra spaces", string.Join("   ", words), held);
            yield return ("order: reversed Latin parts", string.Join(" ", words.Reverse()), held);
            yield return ("middle: one Latin token missing", string.Join(" ", words[..^1]), held);
        }
        yield return ("married-name prefix, Latin", SearchNameTables.SurnamesA[random.Next(SearchNameTables.SurnamesA.Length)].Wg + " " + latin, held);
        foreach (var (label, mode) in new[] { ("replaced", 0), ("dropped", 1), ("swapped", 2) })
            if (LatinTypo(latin, mode, random) is { } changed) yield return ("typo: one Latin letter " + label, changed, held);
    }

    private static IEnumerable<(string, string, string[])> HanVariants(string[] held, Random random)
    {
        var han = held.FirstOrDefault(n => n.Length > 1 && n.All(c => c is >= '㐀' and <= '鿿'));
        if (han is null) yield break;
        yield return ("typo: one CJK char replaced", ReplaceCjk(han, random), held);
        yield return ("middle: one CJK char missing", han[..^1], held);
        yield return ("order: CJK given name first", han[1..] + han[0], held);
        yield return ("married-name prefix, CJK", SearchNameTables.SurnamesA[random.Next(SearchNameTables.SurnamesA.Length)].Hant + han, held);
        if (Parse(han) is not { } person) yield break;
        if (person.Hans != person.Hant)
            yield return ("variant char: alternate script", person.Hans == han ? person.Hant : person.Hans, held);
        yield return ("Wade-Giles query", person.Latin(0, GivenFormat.Hyphen), held);
        yield return ("Hanyu Pinyin query", person.Latin(1, GivenFormat.Joined), held);
        yield return ("Tongyong query", person.Latin(2, GivenFormat.Hyphen), held);
    }

    private static readonly Dictionary<string, Func<ProbeName, Random, string[]>> Holdings = new(StringComparer.Ordinal)
    {
        ["H0"] = (p, r) => [p.Hant, p.Latin(0, GivenFormat.Hyphen)],
        ["Hwg"] = (p, r) => [p.Latin(0, GivenFormat.Hyphen)],
        ["Hpy"] = (p, r) => [p.Latin(1, GivenFormat.Joined)],
        ["Hty"] = (p, r) => [p.Latin(2, GivenFormat.Hyphen)],
        ["Hhant"] = (p, r) => [p.Hant],
        ["Hhans"] = (p, r) => [p.Hans],
        ["Halias"] = (p, r) => { var o = p.Other(r); return [o.Hant, o.Latin(0, GivenFormat.Hyphen), p.Hant, p.Latin(0, GivenFormat.Hyphen)]; },
    };
    private static readonly string[] EnglishNames = ["David", "Peter", "Michael", "Jason", "Amy", "Grace", "Linda", "Kevin", "Eric", "Cindy"];
    private static readonly NameCharacter[] AllCjk = SearchNameTables.SurnamesA.Concat(SearchNameTables.MaleA).Concat(SearchNameTables.FemaleA).ToArray();
    private static string ReplaceCjk(string name, Random random)
    {
        int i = random.Next(name.Length);
        char c;
        do c = AllCjk[random.Next(AllCjk.Length)].Hant[0]; while (c == name[i]);
        return name[..i] + c + name[(i + 1)..];
    }
    private static string? LatinTypo(string name, int mode, Random random)
    {
        var eligible = Enumerable.Range(0, name.Length).Where(i => char.IsAsciiLetter(name[i]));
        if (mode == 2)
            eligible = eligible.Where(i => i + 1 < name.Length && char.IsAsciiLetter(name[i + 1])
                && char.ToLowerInvariant(name[i]) != char.ToLowerInvariant(name[i + 1]));
        var indices = eligible.ToArray();
        if (indices.Length == 0) return null;
        var at = indices[random.Next(indices.Length)];
        if (mode == 2) return name[..at] + name[at + 1] + name[at] + name[(at + 2)..];
        if (mode == 1) return name.Remove(at, 1);
        char c;
        do c = (char)('a' + random.Next(26)); while (char.ToLowerInvariant(name[at]) == c);
        return name[..at] + (char.IsUpper(name[at]) ? char.ToUpperInvariant(c) : c) + name[(at + 1)..];
    }
    private static string Full(string s) => string.Concat(s.Select(ch => ch switch
    {
        ' ' => '\u3000',
        >= '!' and <= '~' => (char)(ch + 0xFEE0),
        _ => ch
    }));

    private static string? SimplifyOne(ProbeName p, Random random)
    {
        var differences = Enumerable.Range(0, p.Hant.Length).Where(i => p.Hant[i] != p.Hans[i]).ToArray();
        if (differences.Length == 0) return null;
        var i = differences[random.Next(differences.Length)];
        return p.Hant[..i] + p.Hans[i] + p.Hant[(i + 1)..];
    }

    private static readonly (string Kind, string Hold, int Draws, Func<ProbeName, Random, string?> Q)[] Kinds =
    {
    ("identical CJK", "H0", 1, (p, r) => p.Hant),
    ("identical Latin (title case)", "H0", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen)),
    ("identical Latin (bank form, upper)", "H0", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen).ToUpperInvariant()),
    ("CJK query, list romanised only: Wade-Giles", "Hwg", 1, (p, r) => p.Hant),
    ("CJK query, list romanised only: Hanyu Pinyin", "Hpy", 1, (p, r) => p.Hant),
    ("CJK query, list romanised only: Tongyong", "Hty", 1, (p, r) => p.Hant),
    ("Wade-Giles query, list CJK only", "Hhant", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen)),
    ("Hanyu Pinyin query, list CJK only", "Hhant", 1, (p, r) => p.Latin(1, GivenFormat.Joined)),
    ("Tongyong query, list CJK only", "Hhant", 1, (p, r) => p.Latin(2, GivenFormat.Hyphen)),
    ("Latin system: Pinyin query vs Wade-Giles list", "Hwg", 1, (p, r) => p.Latin(1, GivenFormat.Joined)),
    ("Latin system: Wade-Giles query vs Pinyin list", "Hpy", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen)),
    ("Latin system: Tongyong query vs Wade-Giles list", "Hwg", 1, (p, r) => p.Latin(2, GivenFormat.Hyphen)),
    ("Latin system: Wade-Giles query vs Tongyong list", "Hty", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen)),
    ("Latin format: given joined (list hyphenated)", "Hwg", 1, (p, r) => p.Latin(0, GivenFormat.Joined)),
    ("Latin format: given spaced (list hyphenated)", "Hwg", 1, (p, r) => p.Latin(0, GivenFormat.Spaced)),
    ("Latin format: hyphenated (list Pinyin joined)", "Hpy", 1, (p, r) => p.Latin(1, GivenFormat.Hyphen)),
    ("Latin format: spaced (list Pinyin joined)", "Hpy", 1, (p, r) => p.Latin(1, GivenFormat.Spaced)),
    ("order: Latin given name first", "H0", 1, (p, r) => p.LatinGivenFirst(0)),
    ("order: surname, given", "H0", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen).Replace(" ", ", ")),
    ("order: CJK given name first", "H0", 1, (p, r) => string.Concat(p.Given.Select(g => g.Hant)) + p.Surname.Hant),
    ("variant char: full simplified query, list traditional", "Hhant", 1, (p, r) => p.Hans == p.Hant ? null : p.Hans),
    ("variant char: traditional query, list simplified", "Hhans", 1, (p, r) => p.Hans == p.Hant ? null : p.Hant),
    ("variant char: one char simplified, list traditional", "Hhant", 2, SimplifyOne),
    ("typo: one CJK char replaced", "H0", 2, (p, r) => ReplaceCjk(p.Hant, r)),
    ("typo: one Latin letter replaced", "H0", 2, (p, r) => LatinTypo(p.Latin(0, GivenFormat.Hyphen), 0, r)),
    ("typo: one Latin letter dropped", "H0", 2, (p, r) => LatinTypo(p.Latin(0, GivenFormat.Hyphen), 1, r)),
    ("typo: two adjacent Latin letters swapped", "H0", 2, (p, r) => LatinTypo(p.Latin(0, GivenFormat.Hyphen), 2, r)),
    ("middle: English given name added", "H0", 2, (p, r) => EnglishNames[r.Next(10)] + " " + p.Latin(0, GivenFormat.Hyphen)),
    ("middle: one given syllable missing (Latin)", "H0", 1, (p, r) => p.Given.Length < 2 ? null : p.Surname.Wg.ToTitle() + " " + p.Given[0].Wg.ToTitle()),
    ("middle: one given char missing (CJK)", "H0", 1, (p, r) => p.Given.Length < 2 ? null : p.Surname.Hant + p.Given[0].Hant),
    ("married-name prefix, CJK", "H0", 2, (p, r) => { NameCharacter s; do s = SearchNameTables.SurnamesA[r.Next(12)]; while (s == p.Surname); return s.Hant + p.Hant; }),
    ("married-name prefix, Latin", "H0", 2, (p, r) => { NameCharacter s; do s = SearchNameTables.SurnamesA[r.Next(12)]; while (s == p.Surname); return s.Wg.ToTitle() + " " + p.Latin(0, GivenFormat.Hyphen); }),
    ("alias only: CJK query", "Halias", 1, (p, r) => p.Hant),
    ("alias only: Latin query", "Halias", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen)),
    ("width/case: full-width Latin", "H0", 1, (p, r) => Full(p.Latin(0, GivenFormat.Hyphen).ToUpperInvariant())),
    ("width/case: lower case", "H0", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen).ToLowerInvariant()),
    ("width/case: extra spaces", "H0", 1, (p, r) => "  " + p.Latin(0, GivenFormat.Hyphen).Replace(" ", "   ") + "  "),
    ("width/case: spaces around hyphen", "H0", 1, (p, r) => p.Latin(0, GivenFormat.Hyphen).Replace("-", " - ")),
    ("width/case: space inside CJK name", "H0", 1, (p, r) => p.Hant[..1] + " " + p.Hant[1..]),
};

}
