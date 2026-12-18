using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>A suspect's own clause: <paramref name="A"/> the entity, <paramref name="J"/> the sentence, <paramref name="Solo"/> no
/// other suspect named in it, <paramref name="Local"/> within the sentence, <paramref name="Carry"/> the tail of the sentence before
/// joined to a sentence naming no suspect, <paramref name="Types"/> the trigger types in it.</summary>
internal sealed record ClauseWindow(int A, int J, string Form, string Span, bool Solo, bool Local, bool Carry, HashSet<string> Types);

/// <summary>A window and the event model's answer for (form, span).</summary>
internal sealed record ClauseReading(ClauseWindow V, IReadOnlyDictionary<string, float> Prob);

/// <summary>Each suspect's own clause asked alone through the event model (watchlist-and-adverse-information.md#clauses).</summary>
internal static class ClauseWindows
{
    internal const int MaxWindows = 480, MinPart = 4, Before = 72, After = 92, MaxCarried = 112, MaxCarriedTail = 90;
    private const string ClauseMarks = "，,：:";
    private const string Suspect = "PER-Suspect";

    internal static readonly Regex Cut = new(@"另案|他案|本案|本件|本次|這次|至於|另因|另涉|[；;。！？]");
    internal static readonly Regex Hint = new(@"偵|查|辦|案|嫌|捕|獲|扣|押|審|訊|傳|問|送|判|訴|保|釋|罰|裁|刑|搜|沒收|通緝|收監|拘|約談|移交|到案|具結");
    internal static readonly Regex Past = new(@"前科|前案|他案|另案|刑滿|服刑|出獄|累犯|假釋|曾犯|曾因|曾遭|曾經|曾被|前曾|先前曾");

    private readonly record struct Hit(int A, string Form, int Pos, int End);

    /// <summary>The windows asked, one a distinct (entity, sentence, span, form), at most 480; null when the model does not give one
    /// answer a window.</summary>
    internal static ILookup<int, ClauseReading>? Read(string text, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, INewsModel model,
        Func<string, string, bool> fits)
    {
        var windows = Propose(lines, people, fits).DistinctBy(z => (z.A, z.J, z.Span, z.Form)).Take(MaxWindows).ToArray();
        var answers = windows.Length == 0 ? [] : model.Events(text, [.. windows.Select(w => (w.Form, w.Span))]);
        return answers.Count != windows.Length ? null : windows.Zip(answers, (v, p) => new ClauseReading(v, p)).ToLookup(w => w.V.A);
    }

    internal static IEnumerable<ClauseWindow> Propose(IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, Func<string, string, bool> fits)
    {
        var all = people.SelectMany((e, a) => e.Forms.Where(f => f.Length > 1).Distinct().Select(f => (a, f)))
            .GroupBy(t => t.f, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).Select(g => g.First()).ToArray();
        var hits = lines.Select(s => Hits(s, all, people)).ToArray();
        return Enumerable.Range(0, lines.Count).Where(j => Hint.IsMatch(lines[j]))
            .SelectMany(j => hits[j].SelectMany(hit => Own(lines[j], j, hit, hits[j], fits)).Concat(Carried(lines, j, hits, fits)));
    }

    private static List<Hit> Hits(string s, (int a, string f)[] all, IReadOnlyList<TaggedEntity> people) =>
        all.SelectMany(t => Places(s, t.f).Select(i => new Hit(t.a, t.f, i, i + t.f.Length))).OrderBy(t => t.Pos).ThenByDescending(t => t.End)
            .Where(t => people[t.A].Role == Suspect).Aggregate(new List<Hit>(), (hits, t) =>
            {
                if (hits.Count == 0 || t.Pos >= hits[^1].End) hits.Add(t);
                return hits;
            });

    private static IEnumerable<int> Places(string s, string f)
    {
        for (int i = s.IndexOf(f, StringComparison.OrdinalIgnoreCase); i >= 0; i = s.IndexOf(f, i + f.Length, StringComparison.OrdinalIgnoreCase)) yield return i;
    }

    // The clause between clause marks, the same widened by a clause where no other suspect is named there, and 72 characters
    // before and 92 after the name; each within the stop words and sentence ends round the name.
    private static List<ClauseWindow> Own(string s, int j, Hit hit, List<Hit> hits, Func<string, string, bool> fits)
    {
        var boundaries = Cut.Matches(s).Select(m => m.Index).Append(s.Length).Prepend(0).Distinct().Order().ToArray();
        var clauses = Enumerable.Range(0, s.Length).Where(i => ClauseMarks.Contains(s[i])).ToArray();
        var left = boundaries.Last(i => i <= hit.Pos);
        var right = boundaries.First(i => i > hit.Pos);
        int l = Math.Max(left, clauses.Where(i => i < hit.Pos).DefaultIfEmpty(-1).Last() + 1);
        int r = clauses.Where(i => i >= hit.End).DefaultIfEmpty(right).First();
        r = Math.Min(r, right);
        int nearL = Math.Max(left, clauses.Where(i => i < l - 1).DefaultIfEmpty(-1).Last() + 1);
        int nearR = Math.Min(right, clauses.Where(i => i > r).DefaultIfEmpty(right).First());
        int reducedL = hits.Any(t => t.A != hit.A && t.Pos >= nearL && t.Pos < l) ? l : nearL;
        int reducedR = hits.Any(t => t.A != hit.A && t.Pos >= r && t.Pos < nearR) ? r : nearR;
        return new[] { (l, r), (reducedL, reducedR), (Math.Max(left, hit.Pos - Before), Math.Min(right, hit.End + After)) }.Distinct()
            .Where(x => !(x.Item2 <= x.Item1 || x.Item2 < hit.End)).Select(x => (b: x.Item1, e: x.Item2, part: s[x.Item1..x.Item2].Trim()))
            .Where(x => !(x.part.Length < MinPart || !Hint.IsMatch(x.part) || !x.part.Contains(hit.Form, StringComparison.OrdinalIgnoreCase) || !fits(hit.Form, x.part)))
            .Select(x => new ClauseWindow(hit.A, j, hit.Form, x.part, !hits.Any(t => t.A != hit.A && t.Pos >= x.b && t.Pos < x.e), true, false, Types(x.part)))
            .ToList();
    }

    // A short sentence naming no suspect carries the last suspect named at the end of the sentence before, when only that one was.
    private static IEnumerable<ClauseWindow> Carried(IReadOnlyList<string> lines, int j, List<Hit>[] hits, Func<string, string, bool> fits)
    {
        var s = lines[j];
        var prev = j > 0 ? hits[j - 1] : [];
        if (!(j > 0 && hits[j].Count == 0 && prev.Count > 0 && s.Length <= MaxCarried && !Cut.IsMatch(TextSpacing.TrimEndFullStops(s)))) return [];
        var last = prev[^1];
        if (!(prev.All(t => t.A == last.A) && lines[j - 1].Length - last.Pos <= MaxCarriedTail)) return [];
        var part = lines[j - 1][last.Pos..] + "\n" + s;
        return fits(last.Form, part) ? [new ClauseWindow(last.A, j, last.Form, part, true, false, true, Types(s))] : [];
    }

    /// <summary>The label's cue in a window: for `prior` a word of an earlier case, else a trigger of the label's kind.</summary>
    internal static bool Cue(ClauseWindow v, int k, string kind) => k == Owners.OwnerFeatures.Prior ? Past.IsMatch(v.Span) : v.Types.Contains(kind);

    private static HashSet<string> Types(string s) => EventTriggers.Placed(s).Select(z => z.Type.ToString()).ToHashSet();
}
