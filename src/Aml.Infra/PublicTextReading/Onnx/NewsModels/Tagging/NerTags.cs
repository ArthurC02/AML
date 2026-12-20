namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class NerTags
{
    /// <summary>The most probable tag sequence in which every I- follows a B- or I- of its role, not the best tag per token.</summary>
    internal static string[] Decode(float[,] probs, string[] tags)
    {
        int n = probs.GetLength(0), k = tags.Length;
        var score = new double[k];
        var back = new int[n, k];
        for (var j = 0; j < k; j++) score[j] = Allowed(tags, -1, j) ? Math.Log(Math.Max(probs[0, j], 1e-9)) : double.NegativeInfinity;
        for (var t = 1; t < n; t++) score = ViterbiStep(score, probs, t, tags, back);
        var path = new string[n];
        var last = 0;
        for (var j = 1; j < k; j++) last = score[j] > score[last] ? j : last;
        for (var t = n - 1; t >= 0; t--) { path[t] = tags[last]; last = t > 0 ? back[t, last] : last; }
        return path;
    }

    // The best score of each tag at token t, and in `back` the tag before it on that path.
    private static double[] ViterbiStep(double[] score, float[,] probs, int t, string[] tags, int[,] back)
    {
        var next = new double[tags.Length];
        for (var j = 0; j < tags.Length; j++)
        {
            var (best, arg) = BestBefore(score, tags, j);
            next[j] = best + Math.Log(Math.Max(probs[t, j], 1e-9));
            back[t, j] = arg;
        }
        return next;
    }

    // A tag may follow another (from: -1 at the start) unless it is an I- that does not continue a B- or I- of its role.
    private static bool Allowed(string[] tags, int from, int to) => !tags[to].StartsWith("I-", StringComparison.Ordinal)
        || (from >= 0 && tags[from] != "O" && tags[from][2..] == tags[to][2..]);

    internal static (double Best, int Arg) BestBefore(double[] score, string[] tags, int to)
    {
        var (best, arg) = (double.NegativeInfinity, 0);
        for (var i = 0; i < tags.Length; i++) (best, arg) = Allowed(tags, i, to) && score[i] > best ? (score[i], i) : (best, arg);
        return (best, arg);
    }

    // A span opens at a B- or at an I- that continues no span, and runs over the I- of its role that follow.
    internal static IEnumerable<(int From, int To, string Role)> Spans(IReadOnlyList<string> tags)
    {
        var spans = new List<(int From, int To, string Role)>();
        for (var from = NextOpening(tags, 0); from < tags.Count; from = NextOpening(tags, spans[^1].To))
        {
            var role = tags[from][2..];
            spans.Add((from, SpanEnd(tags, from + 1, role), role));
        }
        return spans;
    }

    private static int NextOpening(IReadOnlyList<string> tags, int i)
    {
        while (i < tags.Count && !tags[i].StartsWith("B-", StringComparison.Ordinal) && !tags[i].StartsWith("I-", StringComparison.Ordinal)) i++;
        return i;
    }

    private static int SpanEnd(IReadOnlyList<string> tags, int i, string role)
    {
        while (i < tags.Count && tags[i].StartsWith("I-", StringComparison.Ordinal) && tags[i][2..] == role) i++;
        return i;
    }
}
