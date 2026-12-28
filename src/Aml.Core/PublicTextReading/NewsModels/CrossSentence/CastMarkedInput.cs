using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal sealed class CastMarkedInput(SentenceMarks marks, int[][] codes, Asking.EvidenceModels.IEventEvidenceModels models)
{
    internal const int Adjacent = 68, Farther = 36, Tail = 32, NeverNamedTail = 60;

    private readonly Dictionary<(int, int), int[]> memo = [];

    internal (int[] Ids, int Segment) Build(int a, int j)
    {
        var body = Words(j, a);
        List<int> v = [models.Classification, .. codes[a], models.Separator];
        if (!body.Contains(Open) && j > 0) v.AddRange([.. Earlier(a, j), models.Separator]);
        int seg = v.Count;
        marks.AppendBody(v, body, j);
        return ([.. v], seg);
    }

    private List<int> Earlier(int a, int j)
    {
        int b = j - 1;
        while (b >= 0 && !Words(b, a).Contains(Open)) b--;
        var prev = new List<int>();
        if (b >= 0) prev.AddRange([.. Named(Words(b, a), b == j - 1 ? Adjacent : Farther), Break]);
        if (b < j - 1) prev.AddRange([Changed(b, j) ? Shift : Break, .. Words(j - 1, a).TakeLast(b < 0 ? NeverNamedTail : Tail)]);
        return prev;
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
        return memo[(j, a)] = marks.Marked(j, spans, r => Coded(r, spans, a));
    }

    private int[] Coded(PersonSpan r, PersonSpan[] spans, int a)
    {
        if (spans.Any(t => t.Start == r.Start && t.End == r.End && t.Person != r.Person)) return [OtherPerson];
        return r.Person == a ? [Open, .. codes[a], Close] : [OtherPerson, .. codes[r.Person]];
    }
}
