using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>The subject reader's input: the subject written as a stand-in name between marks 1 and 2, any other person as 27, and,
/// when the subject is not named in the sentence, the sentences before it back to one naming it, at most three
/// (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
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
        AppendBody(v, body, marks.Phase[j], models);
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

    // At one place the subject's own span comes first.
    private int[] Words(int j, int a)
    {
        if (memo.TryGetValue((j, a), out var existing)) return existing;
        var (v, from) = marks.Spans[j].OrderBy(z => z.Start).ThenByDescending(z => z.Person == a).Aggregate((v: new List<int>(), from: 0), (acc, r) => Step(acc, r, j, a));
        v.AddRange(marks.Piece(j, from, marks.Lines[j].Length));
        return memo[(j, a)] = [.. v];
    }

    private (List<int> v, int from) Step((List<int> v, int from) acc, PersonSpan r, int j, int a)
    {
        if (r.Start < acc.from) return acc;
        acc.v.AddRange(marks.Piece(j, acc.from, r.Start));
        acc.v.AddRange(r.Person == a ? [Open, .. query, Close] : [OtherPerson]);
        return (acc.v, r.End);
    }
}
