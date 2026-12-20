using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>A text's token vectors as the evidence models were trained on them (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class TokenEmbedding
{
    internal const int Step = 192, Overlap = 24;
    private const int Width = TokenVectors.Width;
    private const float StdFloor = .001f;
    private const int Limit = 126, Scale = 4, CentreWeight = 2;

    internal static sbyte[] Vectors(int[] ids, int classification, int separator, Func<int[], float[]> encode)
    {
        if (ids.Length > int.MaxValue / Width) throw new InvalidDataException($"{ids.Length} tokens are more vectors than one array holds");
        var hidden = Hidden(ids, classification, separator, encode);
        Standardise(hidden);
        return Smooth(hidden);
    }

    /// <summary>Each token's states from the window it is central in, rounded through half precision.</summary>
    internal static float[] Hidden(int[] ids, int classification, int separator, Func<int[], float[]> encode)
    {
        var h = new float[ids.Length * Width];
        for (var i = 0; i < ids.Length; i += Step) Window(h, ids, i, classification, separator, encode);
        return h;
    }

    private static void Window(float[] h, int[] ids, int i, int classification, int separator, Func<int[], float[]> encode)
    {
        int a = Math.Max(0, i - Overlap), b = Math.Min(ids.Length, i + Step + Overlap);
        int[] x = [classification, .. ids[a..b], separator];
        var y = encode(x);
        for (var j = 0; j < Math.Min(Step, ids.Length - i) * Width; j++) h[i * Width + j] = (float)(Half)y[(1 + i - a) * Width + j];
    }

    internal static void Standardise(float[] h)
    {
        for (var i = 0; i < h.Length; i += Width) StandardiseToken(h.AsSpan(i, Width));
    }

    private static void StandardiseToken(Span<float> z)
    {
        double sum = 0, sq = 0;
        foreach (var v in z) { sum += v; sq += (double)v * v; }
        float mean = (float)(sum / Width), std = Math.Max(StdFloor, (float)Math.Sqrt(sq / Width - sum * sum / (Width * Width)));
        for (var j = 0; j < Width; j++) z[j] = (z[j] - mean) / std;
    }

    internal static sbyte[] Smooth(float[] h)
    {
        var vectors = new sbyte[h.Length];
        for (var i = 0; i < h.Length; i += Width) SmoothToken(h, vectors, i);
        return vectors;
    }

    // The token before and after, a text's first and last token standing in for their missing neighbour.
    private static void SmoothToken(float[] h, sbyte[] vectors, int i)
    {
        int before = Math.Max(0, i - Width), after = Math.Min(h.Length - Width, i + Width);
        for (var j = 0; j < Width; j++)
            vectors[i + j] = (sbyte)Math.Clamp(MathF.Round((h[before + j] + h[after + j] + CentreWeight * h[i + j]) * Scale), -Limit, Limit);
    }
}
