namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class NerTags
{
    internal static string[] Decode(float[,] probs, string[] tags)
    {
        int n = probs.GetLength(0), k = tags.Length;
        var score = new double[k];
        var back = new int[n][];
        for (var j = 0; j < k; j++) score[j] = Allowed(tags, -1, j) ? 0 : double.NegativeInfinity;
        AddLogs(score, probs, 0);
        for (var t = 1; t < n; t++)
        {
            (score, back[t]) = ViterbiStep(score, tags);
            AddLogs(score, probs, t);
        }
        var path = new string[n];
        var last = 0;
        for (var j = 1; j < k; j++) last = score[j] > score[last] ? j : last;
        for (var t = n - 1; t >= 0; t--) { path[t] = tags[last]; last = t > 0 ? back[t][last] : last; }
        return path;
    }

    private static (double[] Score, int[] Back) ViterbiStep(double[] score, string[] tags)
    {
        var next = new double[tags.Length];
        var back = new int[tags.Length];
        for (var j = 0; j < tags.Length; j++) (next[j], back[j]) = BestBefore(score, tags, j);
        return (next, back);
    }

    private static void AddLogs(double[] score, float[,] probs, int t)
    {
        for (var j = 0; j < score.Length; j++) score[j] += Math.Log(Math.Max(probs[t, j], 1e-9));
    }

    private static bool Allowed(string[] tags, int from, int to) => !tags[to].StartsWith("I-", StringComparison.Ordinal)
        || (from >= 0 && tags[from] != "O" && tags[from][2..] == tags[to][2..]);

    internal static (double Best, int Arg) BestBefore(double[] score, string[] tags, int to)
    {
        var (best, arg) = (double.NegativeInfinity, 0);
        for (var i = 0; i < tags.Length; i++) (best, arg) = Allowed(tags, i, to) && score[i] > best ? (score[i], i) : (best, arg);
        return (best, arg);
    }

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
