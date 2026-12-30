using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal sealed class NerReader(InferenceSession ner, BertWordPiece tokenizer, int tagCount)
{
    private const int MaxTokens = 510, Step = 384;

    internal TokenStates Read(string folded, int hiddenSize)
    {
        var tokens = tokenizer.Encode(folded);
        var sums = new WindowSums(tokens.Count, tagCount, hiddenSize);
        if (tokens.Count == 0) return new(tokens, sums.Probabilities, sums.Hidden);
        foreach (var window in Windows(tokens.Count)) ReadWindow(tokens, window, sums);
        sums.Average();
        return new(tokens, sums.Probabilities, sums.Hidden);
    }

    private void ReadWindow(List<TextToken> tokens, (int Start, int End) window, WindowSums sums)
    {
        var ids = new long[window.End - window.Start + 2];
        ids[0] = tokenizer.Classification; ids[^1] = tokenizer.Separator;
        for (var i = window.Start; i < window.End; i++) ids[i - window.Start + 1] = tokens[i].Id;
        var (logits, states) = EncoderSession.RunWithState(ner, new(ids, new long[ids.Length]), "hidden");
        sums.Add(window, logits, states);
    }

    internal static IEnumerable<(int Start, int End)> Windows(int n)
    {
        var starts = new List<int>();
        for (var s = 0; s <= Math.Max(n - MaxTokens, 0); s += Step) starts.Add(s);
        if (starts[^1] + MaxTokens < n) starts.Add(n - MaxTokens);
        return starts.Select(s => (s, Math.Min(s + MaxTokens, n)));
    }
}
