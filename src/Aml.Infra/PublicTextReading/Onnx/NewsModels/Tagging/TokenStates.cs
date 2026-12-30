using System.Runtime.InteropServices;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal sealed record TokenStates(IReadOnlyList<TextToken> Tokens, float[,] Probabilities, float[,] Hidden)
{
    internal int Size => Hidden.GetLength(1);

    internal int Roles => Probabilities.GetLength(1) / 2;

    internal int Features => Size + 1 + Roles;

    internal float[] Means((int From, int To) mention)
    {
        var values = new float[Features];
        for (var i = mention.From; i < mention.To; i++) AddTokenShare(values, i, mention.To - mention.From);
        return values;
    }

    private void AddTokenShare(float[] values, int i, int count)
    {
        var size = Size;
        AddShare(values.AsSpan(0, size), MemoryMarshal.CreateReadOnlySpan(ref Hidden[i, 0], size), count);
        values[size] += Probabilities[i, 0] / count;
        for (var j = 0; j < Roles; j++) values[size + j + 1] += (Probabilities[i, 2 * j + 1] + Probabilities[i, 2 * j + 2]) / count;
    }

    private static void AddShare(Span<float> values, ReadOnlySpan<float> states, int count)
    {
        for (var j = 0; j < values.Length; j++) values[j] += states[j] / count;
    }
}
