using Aml.Core.SharedKernel.TextCleaning;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal sealed class NerReader(InferenceSession ner, BertWordPiece tokenizer, int tagCount, int hiddenSize, bool asciiLower)
{
    private const int MaxTokens = 510, Step = 384;

    internal List<BertWordPiece.Token> Tokens(string text) => tokenizer.Encode(TextFolding.NfkcKeepingLength(text, asciiLower));

    internal (List<BertWordPiece.Token> Tokens, float[,] Probabilities, float[,]? Hidden) Read(string text, bool needHidden)
    {
        var tokens = Tokens(text);
        // Overlapping windows; each token's label probabilities are averaged over the windows that hold it.
        var probs = new float[tokens.Count, tagCount];
        var windows = new int[tokens.Count];
        var hidden = needHidden ? new float[tokens.Count, hiddenSize] : null;
        if (tokens.Count == 0) return (tokens, probs, hidden);
        foreach (var (s, e) in Windows(tokens.Count)) ReadWindow(tokens, s, e, probs, windows, hidden);
        Average(probs, windows, tokens.Count, tagCount);
        if (hidden is not null) Average(hidden, windows, tokens.Count, hiddenSize);
        return (tokens, probs, hidden);
    }

    // Tokens s to e between [CLS] and [SEP]: their label probabilities and hidden states added to the sums.
    private void ReadWindow(List<BertWordPiece.Token> tokens, int s, int e, float[,] probs, int[] windows, float[,]? hidden)
    {
        var ids = new long[e - s + 2];
        ids[0] = tokenizer.Classification; ids[^1] = tokenizer.Separator;
        for (var i = s; i < e; i++) ids[i - s + 1] = tokens[i].Id;
        var logits = EncoderSession.Run(ner, ids, new long[ids.Length], out var states);
        for (var i = s; i < e; i++) { Softmax(logits, (i - s + 1) * tagCount, tagCount, probs, i); windows[i]++; }
        if (hidden is not null) AddWindowStates(hidden, states, s, e, ids.Length, hiddenSize);
    }

    internal static void AddWindowStates(float[,] hidden, float[]? states, int s, int e, int length, int width)
    {
        if (states is null || states.Length != length * width) throw new InvalidDataException("Invalid encoder hidden states");
        for (var i = s; i < e; i++) AddRow(hidden, i, states, (i - s + 1) * width, width);
    }

    private static void AddRow(float[,] sums, int row, float[] values, int offset, int width)
    {
        for (var j = 0; j < width; j++) sums[row, j] += values[offset + j];
    }

    internal static void Average(float[,] sums, int[] windows, int rows, int columns)
    {
        for (var i = 0; i < rows; i++) DivideRow(sums, i, windows[i], columns);
    }

    private static void DivideRow(float[,] sums, int row, int count, int columns)
    {
        for (var j = 0; j < columns; j++) sums[row, j] /= count;
    }

    internal static IEnumerable<(int Start, int End)> Windows(int n)
    {
        var starts = new List<int>();
        for (var s = 0; s <= Math.Max(n - MaxTokens, 0); s += Step) starts.Add(s);
        if (starts[^1] + MaxTokens < n) starts.Add(n - MaxTokens);
        return starts.Select(s => (s, Math.Min(s + MaxTokens, n)));
    }

    private static void Softmax(float[] logits, int offset, int count, float[,] sums, int row)
    {
        var max = float.MinValue;
        for (var j = 0; j < count; j++) max = Math.Max(max, logits[offset + j]);
        var total = 0f;
        for (var j = 0; j < count; j++) total += MathF.Exp(logits[offset + j] - max);
        for (var j = 0; j < count; j++) sums[row, j] += MathF.Exp(logits[offset + j] - max) / total;
    }
}
