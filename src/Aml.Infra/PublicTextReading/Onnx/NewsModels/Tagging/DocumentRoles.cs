using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

/// <summary>The encoder's hidden states and the tag probabilities of a text's tokens, with the count of roles the tags name.</summary>
internal sealed record TokenStates(float[,] Hidden, float[,] Probabilities, int Roles)
{
    internal int Size => Hidden.GetLength(1);
}

internal static class DocumentRoles
{
    internal static void Apply(InferenceSession session, string normalized, List<BertWordPiece.Token> tokens, float[,] probs, float[,] hidden, string[] tags)
    {
        var (groups, features, mask) = RoleGroups(normalized, tokens, probs, hidden, tags);
        if (groups.Count == 0) return;
        using var result = session.Run([
            NamedOnnxValue.CreateFromTensor("features", new DenseTensor<float>(features.Cast<float>().ToArray(), new[] { groups.Count, features.GetLength(1), features.GetLength(2) })),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<float>(mask.Cast<float>().ToArray(), new[] { groups.Count, mask.GetLength(1) }))]);
        var values = result[0].AsEnumerable<float>().ToArray();
        if (values.Length != groups.Count * (1 + tags.Length / 2) || values.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid document-role logits");
        ApplyRoleBiases(probs, groups, values);
    }

    internal static (List<List<(int From, int To)>> Groups, float[,,] Features, float[,] Mask) RoleGroups(
        string text, IReadOnlyList<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden, string[] labels)
    {
        var greedy = Enumerable.Range(0, tokens.Count).Select(i => labels[Enumerable.Range(0, labels.Length).MaxBy(j => probabilities[i, j])]).ToArray();
        var groups = NerTags.Spans(greedy).GroupBy(s => text[tokens[s.From].Start..tokens[s.To - 1].End], StringComparer.Ordinal)
            .Select(g => g.Select(s => (s.From, s.To)).ToList()).ToList();
        var count = groups.Count == 0 ? 0 : groups.Max(g => g.Count);
        var states = new TokenStates(hidden, probabilities, labels.Length / 2);
        var features = new float[groups.Count, count, states.Size + 1 + states.Roles];
        var mask = new float[groups.Count, count];
        for (var g = 0; g < groups.Count; g++) AddGroupFeatures(features, mask, g, groups[g], states);
        return (groups, features, mask);
    }

    private static void AddGroupFeatures(float[,,] features, float[,] mask, int g, List<(int From, int To)> group, TokenStates states)
    {
        for (var m = 0; m < group.Count; m++)
        {
            mask[g, m] = 1;
            AddMentionFeatures(features, g, m, group[m], states);
        }
    }

    internal static void AddMentionFeatures(float[,,] features, int g, int m, (int From, int To) mention, TokenStates states)
    {
        var values = MentionMeans.Over(states.Hidden, states.Probabilities, mention.From, mention.To, states.Size, states.Roles, 0);
        for (var j = 0; j < values.Length; j++) features[g, m, j] += values[j];
    }

    internal static void ApplyRoleBiases(float[,] probabilities, List<List<(int From, int To)>> groups, float[] biases)
    {
        var classes = probabilities.GetLength(1);
        var logits = new float[classes];
        for (var g = 0; g < groups.Count; g++) ApplyGroupBias(probabilities, groups[g], biases, g, logits);
    }

    private static void ApplyGroupBias(float[,] probabilities, List<(int From, int To)> group, float[] biases, int g, float[] logits)
    {
        foreach (var mention in group) ApplyRoleBias(probabilities, mention, biases, g, logits);
    }

    // `logits` is the caller's buffer of one row.
    internal static void ApplyRoleBias(float[,] probabilities, (int From, int To) mention, float[] biases, int g, float[] logits)
    {
        for (var i = mention.From; i < mention.To; i++) ApplyTokenBias(probabilities, i, biases, g, logits);
    }

    private static void ApplyTokenBias(float[,] probabilities, int i, float[] biases, int g, float[] logits)
    {
        var classes = probabilities.GetLength(1);
        for (var j = 0; j < classes; j++) logits[j] = MathF.Log(Math.Max(probabilities[i, j], 1e-9f)) + biases[g * (1 + classes / 2) + (j + 1) / 2];
        var max = logits.Max();
        var total = logits.Sum(v => MathF.Exp(v - max));
        for (var j = 0; j < classes; j++) probabilities[i, j] = MathF.Exp(logits[j] - max) / total;
    }
}
