namespace Aml.MatchEval;

internal static class SearchVariants
{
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

    private static readonly Dictionary<char, NameCharacter> Surnames = Characters(SearchNameTables.SurnamesA.Concat(SearchNameTables.SurnamesExtra));
    private static readonly Dictionary<char, NameCharacter> Given = Characters(SearchNameTables.MaleA.Concat(SearchNameTables.FemaleA).Concat(SearchNameTables.GivenExtra));

    private static Dictionary<char, NameCharacter> Characters(IEnumerable<NameCharacter> entries) =>
        entries.SelectMany(c => new[] { (c.Hant[0], c), (c.Hans[0], c) }).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().c);

    private static ProbeName? Parse(string name) =>
        name.Length >= 2 && Surnames.TryGetValue(name[0], out var surname) && name.Skip(1).All(Given.ContainsKey)
            ? new ProbeName(surname, [.. name.Skip(1).Select(c => Given[c])]) : null;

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
}
