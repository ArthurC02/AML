using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>Each suspect's own clause asked alone through the event model (watchlist-and-adverse-information.md#clauses).</summary>
internal static class ClauseWindows
{
    internal const int MinPart = 4, Before = 72, After = 92, MaxCarried = 112, MaxCarriedTail = 90;
    private const string ClauseMarks = "，,：:";
    private const string Suspect = "PER-Suspect";

    internal static readonly Regex Cut = new(@"另案|他案|本案|本件|本次|這次|至於|另因|另涉|[；;。！？]");
    internal static readonly Regex Hint = new(@"偵|查|辦|案|嫌|捕|獲|扣|押|審|訊|傳|問|送|判|訴|保|釋|罰|裁|刑|搜|沒收|通緝|收監|拘|約談|移交|到案|具結");
    internal static readonly Regex Past = new(@"前科|前案|他案|另案|刑滿|服刑|出獄|累犯|假釋|曾犯|曾因|曾遭|曾經|曾被|前曾|先前曾");

    private readonly record struct Hit(int Person, string Form, int Start, int End);

    /// <summary>The windows asked, one a distinct (entity, sentence, span, form), the first <see cref="EvidenceBounds.MaxClauseWindows"/>
    /// in sentence order; null when the model does not give one answer a window.</summary>
    internal static ILookup<int, ClauseReading>? Read(string text, IReadOnlyList<string> lines, IReadOnlyList<TaggedEntity> people, INewsModel model,
        Func<string, string, bool> fits)
    {
        var windows = Propose(lines, people, fits).DistinctBy(z => (z.Person, z.SentenceIndex, z.Span, z.Form)).Take(EvidenceBounds.MaxClauseWindows).ToArray();
        var answers = windows.Length == 0 ? [] : model.Events(text, [.. windows.Select(w => (w.Form, w.Span))]);
        return answers.Count != windows.Length ? null : windows.Zip(answers, (v, p) => new ClauseReading(v, p)).ToLookup(w => w.Window.Person);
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
        all.SelectMany(t => FormPlaces.Apart(s, t.f).Select(i => new Hit(t.a, t.f, i, i + t.f.Length))).OrderBy(t => t.Start).ThenByDescending(t => t.End)
            .Where(t => people[t.Person].Role == Suspect).Aggregate(new List<Hit>(), KeepApart);

    private static List<Hit> KeepApart(List<Hit> hits, Hit t)
    {
        if (hits.Count == 0 || t.Start >= hits[^1].End) hits.Add(t);
        return hits;
    }

    // The clause between clause marks, the same widened by a clause where no other suspect is named there, and Before characters
    // before and After after the name; each within the stop words and sentence ends round the name.
    private static List<ClauseWindow> Own(string s, int j, Hit hit, List<Hit> hits, Func<string, string, bool> fits)
    {
        var boundaries = Cut.Matches(s).Select(m => m.Index).Append(s.Length).Prepend(0).Distinct().Order().ToArray();
        var clauses = Enumerable.Range(0, s.Length).Where(i => ClauseMarks.Contains(s[i])).ToArray();
        var left = boundaries.Last(i => i <= hit.Start);
        var right = boundaries.First(i => i > hit.Start);
        int l = Math.Max(left, clauses.Where(i => i < hit.Start).DefaultIfEmpty(-1).Last() + 1);
        int r = clauses.Where(i => i >= hit.End).DefaultIfEmpty(right).First();
        r = Math.Min(r, right);
        int nearL = Math.Max(left, clauses.Where(i => i < l - 1).DefaultIfEmpty(-1).Last() + 1);
        int nearR = Math.Min(right, clauses.Where(i => i > r).DefaultIfEmpty(right).First());
        int reducedL = hits.Any(t => t.Person != hit.Person && t.Start >= nearL && t.Start < l) ? l : nearL;
        int reducedR = hits.Any(t => t.Person != hit.Person && t.Start >= r && t.Start < nearR) ? r : nearR;
        return new[] { (l, r), (reducedL, reducedR), (Math.Max(left, hit.Start - Before), Math.Min(right, hit.End + After)) }.Distinct()
            .Where(x => !(x.Item2 <= x.Item1 || x.Item2 < hit.End)).Select(x => (b: x.Item1, e: x.Item2, part: s[x.Item1..x.Item2].Trim()))
            .Where(x => !(x.part.Length < MinPart || !Hint.IsMatch(x.part) || !x.part.Contains(hit.Form, StringComparison.OrdinalIgnoreCase) || !fits(hit.Form, x.part)))
            .Select(x => new ClauseWindow(hit.Person, j, hit.Form, x.part, !hits.Any(t => t.Person != hit.Person && t.Start >= x.b && t.Start < x.e), true, false, Types(x.part)))
            .ToList();
    }

    // A short sentence naming no suspect carries the last suspect named at the end of the sentence before, when only that one was.
    private static IEnumerable<ClauseWindow> Carried(IReadOnlyList<string> lines, int j, List<Hit>[] hits, Func<string, string, bool> fits)
    {
        var s = lines[j];
        var prev = j > 0 ? hits[j - 1] : [];
        if (!(j > 0 && hits[j].Count == 0 && prev.Count > 0 && s.Length <= MaxCarried && !Cut.IsMatch(TextSpacing.TrimEndFullStops(s)))) return [];
        var last = prev[^1];
        if (!(prev.All(t => t.Person == last.Person) && lines[j - 1].Length - last.Start <= MaxCarriedTail)) return [];
        var part = lines[j - 1][last.Start..] + "\n" + s;
        return fits(last.Form, part) ? [new ClauseWindow(last.Person, j, last.Form, part, true, false, true, Types(s))] : [];
    }

    /// <summary>The label's cue in a window: for `prior` a word of an earlier case, else a trigger of the label's kind.</summary>
    internal static bool Cue(ClauseWindow v, EventLabel label) => label.IsPrior ? Past.IsMatch(v.Span) : v.Types.Contains(label.Kind);

    private static HashSet<string> Types(string s) => EventTriggers.Placed(s).Select(z => z.Type.ToString()).ToHashSet();
}
