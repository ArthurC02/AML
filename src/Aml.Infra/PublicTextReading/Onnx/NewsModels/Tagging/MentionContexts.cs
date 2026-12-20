namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class MentionContexts
{
    internal static float[,] EventContexts(string text, string mention, IReadOnlyList<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden)
    {
        var size = hidden.GetLength(1);
        var contexts = new List<float[]> { ContextFeature(hidden, probabilities, 0, Math.Min(256, tokens.Count), true) };
        contexts.AddRange(Occurrences(text, mention).Select(o => Covering(tokens, o.Start, o.End)).Where(c => c.From < c.To)
            .Select(c => ContextFeature(hidden, probabilities, c.From, c.To, false)));
        var output = new float[contexts.Count, size + 10];
        for (var i = 0; i < contexts.Count; i++) SetRow(output, i, contexts[i]);
        return output;
    }

    // The mention means of the seven roles, then whether the tokens are the document's head; zeros over no tokens.
    private static float[] ContextFeature(float[,] hidden, float[,] probabilities, int a, int b, bool header)
    {
        var values = MentionMeans.Over(hidden, probabilities, a, b, hidden.GetLength(1), 7, 2);
        if (a == b) return values;
        values[^2] = header ? 1 : 0;
        values[^1] = header ? 0 : 1;
        return values;
    }

    private static void SetRow(float[,] matrix, int row, float[] values)
    {
        for (var j = 0; j < matrix.GetLength(1); j++) matrix[row, j] = values[j];
    }

    internal static (int From, int To) Covering(IReadOnlyList<BertWordPiece.Token> tokens, int start, int end) =>
        (FirstEndingAfter(tokens, start), FirstStartingAtOrAfter(tokens, end));

    private static int FirstEndingAfter(IReadOnlyList<BertWordPiece.Token> tokens, int start)
    {
        int lo = 0, hi = tokens.Count;
        while (lo < hi) { var m = (lo + hi) / 2; (lo, hi) = tokens[m].End <= start ? (m + 1, hi) : (lo, m); }
        return lo;
    }

    private static int FirstStartingAtOrAfter(IReadOnlyList<BertWordPiece.Token> tokens, int end)
    {
        int lo = 0, hi = tokens.Count;
        while (lo < hi) { var m = (lo + hi) / 2; (lo, hi) = tokens[m].Start < end ? (m + 1, hi) : (lo, m); }
        return lo;
    }

    internal static List<(int Start, int End)> Occurrences(string text, string value)
    {
        var spans = new List<(int, int)>();
        for (var at = value.Length == 0 ? -1 : text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            spans.Add((at, at + value.Length));
        return spans;
    }
}
