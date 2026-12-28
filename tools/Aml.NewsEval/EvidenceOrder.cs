internal sealed record EvidenceOrder(string Text, string? Name, string[] Terms)
{
    internal sealed record Sentence(int Start, int End, string Body);

    internal IEnumerable<Sentence> Named(IEnumerable<Sentence> spans) =>
        Name is null ? [] : spans.Where(s => s.Body.Contains(Name, StringComparison.Ordinal));

    internal Sentence[] Original()
    {
        var spans = new List<Sentence>();
        var start = 0;
        foreach (var part in Text.Split('。'))
        {
            var end = start + part.Length;
            var limit = end < Text.Length ? end + 1 : end;
            if (!string.IsNullOrWhiteSpace(part)) spans.Add(new(start, limit, part));
            start = limit;
        }
        return [.. spans];
    }

    internal IEnumerable<Sentence> Rank(Sentence[] spans, bool fold)
    {
        if (spans.Length == 0 || Name is null) return [];
        string Search(string value) => fold ? Fold(value) : value;
        var words = Terms.Prepend(Name).Select(Search).Distinct(StringComparer.Ordinal);
        var bodies = spans.Select(s => Search(s.Body)).ToArray();
        var mean = bodies.Average(s => s.Length);
        var weights = words.Select(w => Weights(bodies, w, mean)).ToArray();
        return spans.Index().OrderByDescending(p => weights.Sum(w => w[p.Index])).Select(p => p.Item);
    }

    private static double[] Weights(string[] bodies, string word, double mean)
    {
        var tf = bodies.Select(s => s.Split(word, StringSplitOptions.None).Length - 1).ToArray();
        var idf = Math.Log((bodies.Length + 1d) / (tf.Count(n => n > 0) + 0.5));
        return tf.Select((count, i) => idf * 3 * count / (count + 2 * bodies[i].Length / mean)).ToArray();
    }

    private static string Fold(string text)
    {
        const string original = "羁声驳请释讯侦约谈问话诉处办调查";
        const string mapped = "羈聲駁請釋訊偵約談問話訴處辦調查";
        return string.Concat(text.Select(c => original.IndexOf(c) switch { -1 => c, var i => mapped[i] }));
    }
}
