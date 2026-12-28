using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal sealed class SubjectMarkedInput(SentenceMarks marks, Asking.EvidenceModels.IEventEvidenceModels models)
{
    internal const string StandIn = "甲某";
    internal const int MaxBack = 3, MaxEarlier = 70, Lead = 17;

    private readonly int[] query = [.. models.Tokens(StandIn).Select(t => t.Id)];
    private readonly Dictionary<(int, int), int[]> memo = [];

    internal (int[] Ids, int Segment) Build(int a, int j)
    {
        var body = Words(j, a);
        var v = new List<int> { models.Classification };
        v.AddRange(query);
        v.Add(models.Separator);
        if (!body.Contains(Open) && j > 0) v.AddRange([.. Earlier(a, j), models.Separator]);
        int seg = v.Count;
        marks.AppendBody(v, body, j);
        return ([.. v], seg);
    }

    private int[] Earlier(int a, int j)
    {
        int b = j - 1;
        while (b > Math.Max(0, j - MaxBack) && !Words(b, a).Contains(Open)) b--;
        if (!Words(b, a).Contains(Open)) b = j - 1;
        var prev = Enumerable.Range(b, j - b).SelectMany(n => Words(n, a).Append(Break)).ToArray();
        if (prev.Length <= MaxEarlier) return prev;
        int at = Array.LastIndexOf(prev, Open);
        return at < 0 ? prev[^MaxEarlier..] : [.. prev.Skip(Math.Clamp(at - Lead, 0, prev.Length - MaxEarlier)).Take(MaxEarlier)];
    }

    private int[] Words(int j, int a)
    {
        if (memo.TryGetValue((j, a), out var existing)) return existing;
        var spans = marks.Spans[j].OrderBy(z => z.Start).ThenByDescending(z => z.Person == a);
        return memo[(j, a)] = marks.Marked(j, spans, r => r.Person == a ? [Open, .. query, Close] : [OtherPerson]);
    }
}
