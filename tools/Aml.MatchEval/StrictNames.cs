using System.Text;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;

namespace Aml.MatchEval;

internal enum StrictGrade { None, ShortTwoErrors, TwoErrors, OneError, SameReading, SameName }

internal static partial class LayerScreen
{
    private static StrictGrade StrictName(Form[] own, Form[] other, Parameters config, out bool fragment, out bool crossScript)
    {
        var best = StrictGrade.None;
        fragment = false;
        crossScript = false;
        foreach (var a in own)
            foreach (var b in other)
            {
                if (a.Exact.Count == 0 || b.Exact.Count == 0)
                {
                    // A damaged alias can still share readable text. Its mask cannot qualify as that text.
                    bool Readable(string part) => NameComparison.ExactKeys(part).Any();
                    fragment |= a.Tokens.Intersect(b.Tokens).Any(Readable) || a.Grams.Any(g =>
                        !g.Contains('^') && !g.Contains('$') && b.Grams.Contains(g) && Readable(g));
                    continue;
                }
                if (a.Exact.Overlaps(b.Exact)) return StrictGrade.SameName;
                bool hanA = NameTerms.IsCjk(a.Key), hanB = NameTerms.IsCjk(b.Key);
                crossScript |= hanA != hanB;
                if (a.Readings.Overlaps(b.Readings))
                {
                    if (hanA != hanB) return StrictGrade.SameName;
                    best = StrictGrade.SameReading;
                    continue;
                }
                fragment |= a.Tokens.Intersect(b.Tokens).Any() ||
                    a.Grams.Any(g => !g.Contains('^') && !g.Contains('$') && b.Grams.Contains(g));
                if (hanA != hanB || best >= StrictGrade.OneError) continue;
                if ((!hanA && OnePart(a.Tokens, b.Tokens)) ||
                    (hanA && config.Compounds.Any(s => s + a.Key == b.Key || s + b.Key == a.Key)))
                {
                    best = StrictGrade.OneError;
                    continue;
                }
                var x = a.Key.EnumerateRunes().ToArray();
                var y = b.Key.EnumerateRunes().ToArray();
                bool two = Math.Min(x.Length, y.Length) >= 4 || LatinParts(a.Tokens) && LatinParts(b.Tokens);
                int distance = EditDistance(x, y, 2);
                if (distance == 1) best = StrictGrade.OneError;
                else if (distance == 2 && best < StrictGrade.TwoErrors) best = two ? StrictGrade.TwoErrors : StrictGrade.ShortTwoErrors;
            }
        return best;
    }

    private static bool LatinParts(string[] parts) =>
        parts.Count(p => p.EnumerateRunes().Any(r => Rune.IsLetter(r) &&
            (r.Value is >= 0x41 and <= 0x024f or >= 0x1e00 and <= 0x1eff or >= 0xab30 and <= 0xab6f))) >= 2;

    private static bool OnePart(string[] a, string[] b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (a.Length == 0 || b.Length != a.Length + 1) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return a.AsSpan(i).SequenceEqual(b.AsSpan(i + 1));
    }

    // Unrestricted Damerau-Levenshtein on Unicode scalars, including a swap followed by insertion.
    private static int EditDistance(Rune[] a, Rune[] b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
        int n = a.Length, m = b.Length, infinity = n + m;
        var d = new int[n + 2, m + 2];
        var last = new Dictionary<Rune, int>();
        d[0, 0] = infinity;
        for (int i = 0; i <= n; i++) { d[i + 1, 0] = infinity; d[i + 1, 1] = i; }
        for (int j = 0; j <= m; j++) { d[0, j + 1] = infinity; d[1, j + 1] = j; }
        for (int i = 1; i <= n; i++)
        {
            int column = 0;
            for (int j = 1; j <= m; j++)
            {
                int row = last.GetValueOrDefault(b[j - 1]), priorColumn = column;
                bool equal = a[i - 1] == b[j - 1];
                if (equal) column = j;
                d[i + 1, j + 1] = Math.Min(Math.Min(d[i, j] + (equal ? 0 : 1), 1 + Math.Min(d[i + 1, j], d[i, j + 1])),
                    d[row, priorColumn] + i - row + j - priorColumn - 1);
            }
            last[a[i - 1]] = i;
        }
        return d[n + 1, m + 1];
    }

    internal static void CheckStrictNames(System.Text.Json.JsonElement cfg)
    {
        var settings = Parameters.Read(cfg);
        StrictGrade GradeOf(string a, params string[] aliases) => StrictName(Forms([a], settings), Forms(aliases, settings), settings, out _, out _);
        var damaged = StrictName(Forms(["甲乙丙丁"], settings), Forms(["甲乙丙�"], settings), settings, out var fragment, out _);
        if (!fragment || damaged != StrictGrade.None || GradeOf("Α Β", "Γ Δ") == StrictGrade.TwoErrors)
            throw new InvalidDataException("Damaged-name fragment or Latin length exception failed.");
        if (GradeOf("Mark Vale", "Unrelated", "Vale Mark") != StrictGrade.SameName ||
            GradeOf("Mark Lee Vale", "Mark Vale") != StrictGrade.OneError ||
            GradeOf("ABCD", "ACBD") != StrictGrade.OneError || GradeOf("ABCD", "AXCY") != StrictGrade.TwoErrors ||
            GradeOf("甲乙", "丁戊") != StrictGrade.ShortTwoErrors)
            throw new InvalidDataException("Strict aliases, name order, part or error count failed.");
        static int Distance(string a, string b) => EditDistance(a.EnumerateRunes().ToArray(), b.EnumerateRunes().ToArray(), 2);
        if (Distance("ABCD", "ACBD") != 1 || Distance("CA", "ABC") != 2 || Distance("𠀀甲乙", "𠀀乙甲") != 1 ||
            !OnePart(["A", "C"], ["A", "B", "C"]) || OnePart(["A", "C"], ["B", "C", "D"]))
            throw new InvalidDataException("Strict name comparison failed.");
    }
}
