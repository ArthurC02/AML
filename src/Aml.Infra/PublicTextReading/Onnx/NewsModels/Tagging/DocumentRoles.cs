using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class DocumentRoles
{
    internal static void Apply(InferenceSession session, List<List<(int From, int To)>> groups, TokenStates states)
    {
        if (groups.Count == 0) return;
        var (features, mask) = Inputs(groups, states);
        using var result = session.Run([NamedOnnxValue.CreateFromTensor("features", features), NamedOnnxValue.CreateFromTensor("mask", mask)]);
        var values = result[0].AsEnumerable<float>().ToArray();
        if (values.Length != groups.Count * (1 + states.Roles) || values.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid document-role logits");
        ApplyRoleBiases(states.Probabilities, groups, values);
    }

    internal static List<List<(int From, int To)>> Groups(string text, TokenStates states, string[] labels)
    {
        var tokens = states.Tokens;
        var greedy = Enumerable.Range(0, tokens.Count).Select(i => labels[Enumerable.Range(0, labels.Length).MaxBy(j => states.Probabilities[i, j])]).ToArray();
        return [.. NerTags.Spans(greedy).GroupBy(s => text[tokens[s.From].Start..tokens[s.To - 1].End], StringComparer.Ordinal)
            .Select(g => g.Select(s => (s.From, s.To)).ToList())];
    }

    internal static (DenseTensor<float> Features, DenseTensor<float> Mask) Inputs(List<List<(int From, int To)>> groups, TokenStates states)
    {
        var count = groups.Max(g => g.Count);
        var features = new DenseTensor<float>(new[] { groups.Count, count, states.Features });
        var mask = new DenseTensor<float>(new[] { groups.Count, count });
        foreach (var (g, m, mention) in Mentions(groups))
        {
            states.Means(mention).CopyTo(features.Buffer.Span[((g * count + m) * states.Features)..]);
            mask[g, m] = 1;
        }
        return (features, mask);
    }

    private static IEnumerable<(int Group, int Place, (int From, int To) Mention)> Mentions(List<List<(int From, int To)>> groups) =>
        groups.SelectMany((group, g) => group.Select((mention, m) => (g, m, mention)));

    internal static void ApplyRoleBiases(float[,] probabilities, List<List<(int From, int To)>> groups, float[] biases)
    {
        var stride = 1 + probabilities.GetLength(1) / 2;
        foreach (var (g, _, mention) in Mentions(groups)) ApplyRoleBias(probabilities, mention, biases.AsSpan(g * stride, stride));
    }

    internal static void ApplyRoleBias(float[,] probabilities, (int From, int To) mention, ReadOnlySpan<float> bias)
    {
        for (var i = mention.From; i < mention.To; i++) ApplyTokenBias(probabilities, i, bias);
    }

    private static void ApplyTokenBias(float[,] probabilities, int i, ReadOnlySpan<float> bias)
    {
        Span<float> logits = stackalloc float[probabilities.GetLength(1)];
        for (var j = 0; j < logits.Length; j++) logits[j] = MathF.Log(Math.Max(probabilities[i, j], 1e-9f)) + bias[(j + 1) / 2];
        var max = float.NegativeInfinity;
        foreach (var logit in logits) max = Math.Max(max, logit);
        var total = 0d;
        foreach (var logit in logits) total += MathF.Exp(logit - max);
        for (var j = 0; j < logits.Length; j++) probabilities[i, j] = MathF.Exp(logits[j] - max) / (float)total;
    }
}
