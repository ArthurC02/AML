using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>Per sentence which case it speaks of: −2 this case, −1 an earlier hearing of it, 0 none said, 1 an earlier time, 2 an
/// earlier case; a sentence saying nothing keeps 1 after an earlier case for two sentences while the same suspects or none are
/// named (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
internal static class CasePhases
{
    internal const int ThisCase = -2, EarlierHearing = -1, Unsaid = 0, EarlierTime = 1, EarlierCase = 2;
    private const string Suspect = "PER-Suspect";

    private static readonly Regex Changes = new(@"(?<same>原審|前審|一審|二審|三審|歷審|更審|發回|上訴審|前經.{0,9}法院|原判決|先前裁定|原裁定)|(?<now>本案|本次|本件|此案|這次|這起|這回|現今|如今|目前|這宗|近來)|(?<old>前案|他案|另案|舊案|前科|累犯|刑滿|出獄|服刑|假釋|曾犯|前因|曾因|前曾|曾遭|曾被|過去曾|早年曾|另因)|(?<back>過去|早年|當年|先前|此前|曾經|曾於|之前|早在|多年前)|(?<switch>至於|另名|另位|另一名|另外一名)");

    private sealed class Carry
    {
        internal HashSet<int> Last = [];
        internal int Left;
    }

    private static int Code(Match m) => m.Groups["same"].Success ? EarlierHearing : m.Groups["now"].Success ? ThisCase : m.Groups["old"].Success ? EarlierCase
        : m.Groups["back"].Success ? EarlierTime : Unsaid;

    internal static int[] Of(IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people)
    {
        var unique = people.SelectMany((e, i) => e.Forms.Distinct().Where(f => f.Length > 1).Select(f => (i, f)))
            .GroupBy(t => t.f, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).Select(g => g.First()).ToArray();
        var carry = new Carry();
        return [.. lines.Select(s => Step(s, Named(s, unique, people), carry))];
    }

    // The suspects among the names placed left to right, a name never inside an earlier one.
    private static HashSet<int> Named(string s, (int i, string f)[] unique, IReadOnlyList<TaggedEntity> people) =>
        unique.SelectMany(t => Places(s, t.f).Select(b => (a: t.i, b, e: b + t.f.Length))).OrderBy(r => r.b).ThenByDescending(r => r.e)
            .Aggregate(new List<(int a, int b, int e)>(), (names, t) =>
            {
                if (names.Count == 0 || names[^1].e <= t.b) names.Add(t);
                return names;
            }).Select(t => t.a).Where(a => people[a].Role == Suspect).ToHashSet();

    private static IEnumerable<int> Places(string s, string f)
    {
        for (int b = s.IndexOf(f, StringComparison.OrdinalIgnoreCase); b >= 0; b = s.IndexOf(f, b + f.Length, StringComparison.OrdinalIgnoreCase)) yield return b;
    }

    private static int Step(string s, HashSet<int> named, Carry carry)
    {
        int start = carry.Left > 0 && (named.Count == 0 || named.Overlaps(carry.Last)) ? 1 : 0;
        if (start == 0) carry.Left = 0;
        var recent = Changes.Matches(s).LastOrDefault(t => t.Index <= s.Length);
        var phase = recent == null ? start : Code(recent);
        if (phase == EarlierCase) carry.Last = named;
        carry.Left = phase == EarlierCase ? 2 : phase <= 0 ? 0 : carry.Left - 1;
        return phase;
    }
}
