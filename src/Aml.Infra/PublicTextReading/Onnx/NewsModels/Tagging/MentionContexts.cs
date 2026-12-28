namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class MentionContexts
{
    internal static float[,] EventContexts(string text, string mention, TokenStates states)
    {
        List<(int From, int To)> contexts = [(0, Math.Min(256, states.Tokens.Count)),
            .. Occurrences(text, mention).Select(o => Covering(states.Tokens, o.Start, o.End)).Where(c => c.From < c.To)];
        var output = new float[contexts.Count, states.Features + 2];
        for (var i = 0; i < contexts.Count; i++)
        {
            SetRow(output, i, states.Means(contexts[i]));
            output[i, states.Features + (i == 0 ? 0 : 1)] = contexts[i].To > contexts[i].From ? 1 : 0;
        }
        return output;
    }

    private static void SetRow(float[,] matrix, int row, float[] values)
    {
        for (var j = 0; j < values.Length; j++) matrix[row, j] = values[j];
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
