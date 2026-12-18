using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>The cast reader's input: every person by their code, the subject between marks 1 and 2, another person after 27, a
/// span two persons share as 27 alone; when the subject is not named in the sentence, the nearest earlier sentence naming it and
/// the tail of the sentence before (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
internal sealed class CastMarkedInput(SentenceMarks marks, int[][] codes, Asking.IEventEvidenceModels models)
{
    internal const int Adjacent = 68, Farther = 36, Tail = 32, NeverNamedTail = 60;

    private readonly Dictionary<(int, int), int[]> memo = [];

    /// <summary>Null when the subject is named, here or earlier, but its mark does not fit in the input.</summary>
    internal (int[] Ids, int Segment)? Build(int a, int j)
    {
        var body = Words(j, a);
        bool named = body.Contains(Open);
        var v = new List<int> { models.Classification };
        v.AddRange(codes[a]);
        v.Add(models.Separator);
        var (prev, back) = !named && j > 0 ? Earlier(a, j) : ([], -1);
        if (!named && j > 0) v.AddRange([.. prev, models.Separator]);
        int seg = v.Count;
        if (marks.Phase[j] != 0) v.Add(marks.Phase[j] > 0 ? EarlierPhase : LaterPhase);
        int room = MaxInput - v.Count - 1;
        int center = Array.IndexOf(body, Open);
        if (center < 0) center = Array.FindIndex(body, z => z >= FirstKind && z < Then);
        int start = Math.Clamp(center - room / 3, 0, Math.Max(0, body.Length - room));
        v.AddRange(body.Skip(start).Take(room));
        v.Add(models.Separator);
        return (named || (back > 0 && back <= j)) && !v.Contains(Open) ? null : ([.. v], seg);
    }

    private (List<int> Prev, int Back) Earlier(int a, int j)
    {
        int b = j - 1;
        while (b >= 0 && !Words(b, a).Contains(Open)) b--;
        var prev = new List<int>();
        if (b >= 0) prev.AddRange([.. Named(Words(b, a), b == j - 1 ? Adjacent : Farther), Break]);
        if (b < j - 1) prev.AddRange([Changed(b, j) ? Shift : Break, .. Words(j - 1, a).TakeLast(b < 0 ? NeverNamedTail : Tail)]);
        return (prev, b >= 0 ? j - b : j + 1);
    }

    private static IEnumerable<int> Named(int[] src, int len)
    {
        int at = Array.LastIndexOf(src, Open);
        return src.Skip(Math.Clamp(at - len / 3, 0, Math.Max(0, src.Length - len))).Take(len);
    }

    // A word of time or a change of subject, or a change of case phase, from after the sentence naming the subject to this one.
    private bool Changed(int b, int j) =>
        Enumerable.Range(Math.Max(0, b + 1), j - Math.Max(0, b + 1) + 1).Any(t => marks.Tags[t].Values.Any(h => h >= Then && h <= Shift) || (t > 0 && marks.Phase[t] != marks.Phase[t - 1]));

    private int[] Words(int j, int a)
    {
        if (memo.TryGetValue((j, a), out var existing)) return existing;
        var spans = marks.Spans[j];
        var (v, from) = spans.Aggregate((v: new List<int>(), from: 0), (acc, r) =>
        {
            if (r.B < acc.from) return acc;
            acc.v.AddRange(marks.Piece(j, acc.from, r.B));
            acc.v.AddRange(spans.Any(t => t.B == r.B && t.End == r.End && t.A != r.A) ? [OtherPerson] : r.A == a ? [Open, .. codes[a], Close] : [OtherPerson, .. codes[r.A]]);
            return (acc.v, r.End);
        });
        v.AddRange(marks.Piece(j, from, marks.Lines[j].Length));
        return memo[(j, a)] = [.. v];
    }
}
