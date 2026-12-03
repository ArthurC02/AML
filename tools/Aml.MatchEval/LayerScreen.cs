using System.Text;
using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Shared;

namespace Aml.MatchEval;

internal sealed record LayerPair(string Key, int Rank, StrictGrade Strict, bool ExactName, bool NameDiffers, IdentityResult Identity)
{
    internal string Today => Identity.Decision switch { IdentityDecision.Match => "MATCH", IdentityDecision.NoMatch => "NO_MATCH", _ => "REVIEW" };
    internal string PreviousRule => Today == "REVIEW" ? "" : Identity.ReasonCodes[0];
}

internal static partial class LayerScreen
{
    private sealed record Parameters(double Floor, int Cap, int Years, int Partial,
        string[] Shape, string[] Near, string[] Compounds)
    {
        internal static Parameters Read(JsonElement cfg)
        {
            T Get<T>(string key) => cfg.GetProperty(key).Deserialize<T>()!;
            var shape = Get<string[]>("surnameShapeGroups");
            return new(Get<double>("l1DiceFloor"), Get<int>("primaryCap"), Get<int>("birthToleranceYears"), Get<int>("minPartialLength"),
                shape,
                [.. shape, .. Get<string[]>("keyboardRows"), .. Get<string[]>("homophoneGroups")],
                [.. Get<string[]>("compoundSurnames").OrderByDescending(s => s.Length)]);
        }
    }

    private sealed record Form(string Raw, string Key, HashSet<string> Grams, string[] Tokens, string[] Surnames,
        HashSet<string> Exact, HashSet<string> Readings);

    private static Form MakeForm(string raw, Parameters config)
    {
        var key = NameTerms.Key(raw);
        var tokens = NameTerms.Tokens(raw);
        var surname = NameTerms.IsCjk(key) ? config.Compounds.FirstOrDefault(s => key.StartsWith(NameTerms.Key(s), StringComparison.Ordinal))
            ?? key.EnumerateRunes().First().ToString() : raw.Contains(',') ? NameTerms.Key(raw.Split(',')[0]) : tokens.LastOrDefault() ?? "";
        var shape = config.Shape.Where(g => surname.Length > 0 && g.EnumerateRunes().Any(r => r.ToString() == surname));
        string[] surnames = surname.Length == 0 ? [] : [surname, .. Romanization.ReadingKeys(surname), .. shape];
        return new(raw, key, NameTerms.Grams(key), tokens, surnames, NameComparison.ExactKeys(raw).ToHashSet(StringComparer.Ordinal), NameTerms.ReadingKeys(raw));
    }

    private static bool OneEdit(string a, string b, bool allowSwap = false)
    {
        var x = a.EnumerateRunes().ToArray();
        var y = b.EnumerateRunes().ToArray();
        if (x.Length > y.Length) (x, y) = (y, x);
        if (y.Length - x.Length > 1) return false;
        var first = 0;
        while (first < x.Length && x[first] == y[first]) first++;
        if (first == x.Length) return true;
        if ((x.Length == y.Length ? x.AsSpan(first + 1) : x.AsSpan(first)).SequenceEqual(y.AsSpan(first + 1))) return true;
        return allowSwap && x.Length == y.Length && first + 1 < x.Length &&
            x[first] == y[first + 1] && x[first + 1] == y[first] && x.AsSpan(first + 2).SequenceEqual(y.AsSpan(first + 2));
    }

    private static int Grade(Form[] own, Form[] other, Parameters config)
    {
        int best = 0;
        foreach (var a in own)
            foreach (var b in other)
            {
                var grade = a.Exact.Overlaps(b.Exact) ? a.Raw == b.Raw || NameComparison.CompareNames([a.Raw], [b.Raw]).Detail == null ? 5 : 4
                    : a.Readings.Overlaps(b.Readings) ? 3
                    : OneEdit(a.Key, b.Key) || SimilarGlyph(a.Key, b.Key, config.Near) ? 2
                    : Math.Min(a.Key.EnumerateRunes().Count(), b.Key.EnumerateRunes().Count()) >= config.Partial &&
                        (a.Key.Contains(b.Key, StringComparison.Ordinal) || b.Key.Contains(a.Key, StringComparison.Ordinal)) ? 1 : 0;
                best = Math.Max(grade, best);
                if (grade == 5) return best;
            }
        return best;
    }

    private static bool SimilarGlyph(string a, string b, string[] groups)
    {
        var x = a.EnumerateRunes().ToArray();
        var y = b.EnumerateRunes().ToArray();
        return x.Length == y.Length && x.Zip(y).All(t => t.First == t.Second ||
            groups.Any(g => g.Contains(t.First.ToString(), StringComparison.Ordinal) && g.Contains(t.Second.ToString(), StringComparison.Ordinal)));
    }

    private static Form[] Forms(IReadOnlyList<string> names, Parameters config) =>
        [.. names.Where(NameComparison.IsName).Select(n => MakeForm(n, config)).Where(f => f.Key.Length > 0)];

    private sealed class Member
    {
        public int Passes, Baselines, Rank, Grade;
    }
}
