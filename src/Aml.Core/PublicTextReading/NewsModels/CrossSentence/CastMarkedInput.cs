using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal sealed class CastMarkedInput(SentenceMarks marks, int[][] codes, Asking.EvidenceModels.IEventEvidenceModels models)
{
    internal const int Adjacent = 68, Farther = 36, Tail = 32, NeverNamedTail = 60;

    private readonly Dictionary<(int, int), int[]> memo = [];

    internal (int[] Ids, int Segment)? Build(int a, int j)
    {
        var body = Words(j, a);
        bool named = body.Contains(Open);
        var v = new List<int> { models.Classification };
        v.AddRange(codes[a]);
        v.Add(models.Separator);
        var back = -1;
        if (!named && j > 0)
        {
            (var prev, back) = Earlier(a, j);
            v.AddRange([.. prev, models.Separator]);
        }
        int seg = v.Count;
        AppendBody(v, body, marks.Phase[j], models);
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

    private bool Changed(int b, int j) =>
        Enumerable.Range(Math.Max(0, b + 1), j - Math.Max(0, b + 1) + 1).Any(t => marks.Tags[t].Values.Any(h => h >= Then && h <= Shift) || (t > 0 && marks.Phase[t] != marks.Phase[t - 1]));

    private int[] Words(int j, int a)
    {
        if (memo.TryGetValue((j, a), out var existing)) return existing;
        var spans = marks.Spans[j];
        var (v, from) = spans.Aggregate((v: new List<int>(), from: 0), (acc, r) => Step(acc, r, spans, j, a));
        v.AddRange(marks.Piece(j, from, marks.Lines[j].Length));
        return memo[(j, a)] = [.. v];
    }

    private (List<int> v, int from) Step((List<int> v, int from) acc, PersonSpan r, PersonSpan[] spans, int j, int a)
    {
        if (r.Start < acc.from) return acc;
        acc.v.AddRange(marks.Piece(j, acc.from, r.Start));
        acc.v.AddRange(spans.Any(t => t.Start == r.Start && t.End == r.End && t.Person != r.Person) ? [OtherPerson] : r.Person == a ? [Open, .. codes[a], Close] : [OtherPerson, .. codes[r.Person]]);
        return (acc.v, r.End);
    }
}
