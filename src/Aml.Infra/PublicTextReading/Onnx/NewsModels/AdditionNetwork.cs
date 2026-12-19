using System.Text.Json;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The addition scorer: the mean of two networks of 50 features, 24 tanh units and one sigmoid output
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed class AdditionNetwork
{
    internal const int Features = 50, Hidden = 24;
    private readonly float[][][] nets;

    internal AdditionNetwork(float[][][] nets, float bar)
    {
        if (nets.Any(w => w is null || w.Any(a => a is null))) throw new InvalidDataException("null weights");
        if (nets.Length != 2 || nets.Any(w => !w.Select(a => a.Length).SequenceEqual([Features * Hidden, Hidden, Hidden, 1])))
            throw new InvalidDataException("The addition scorer needs two networks of 50 × 24 × 1 weights");
        if (!float.IsFinite(bar)) throw new InvalidDataException("The addition scorer's bar is not finite");
        this.nets = nets;
        Bar = bar;
    }

    internal float Bar { get; }

    internal static AdditionNetwork Read(string path)
    {
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(path));
            var root = file.RootElement;
            return new(root.GetProperty("nets").Deserialize<float[][][]>() ?? [], root.GetProperty("add").GetSingle());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or InvalidDataException)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not an addition scorer: {e.Message}", e);
        }
    }

    internal float Score(float[] x)
    {
        if (x.Length != Features) throw new InvalidDataException($"The addition scorer takes {Features} features, not {x.Length}");
        float total = 0;
        foreach (var w in nets) total += 1 / (1 + MathF.Exp(-Output(w, x)));
        if (!float.IsFinite(total)) throw new InvalidDataException("The addition scorer gave no finite score");
        return total / 2;
    }

    private static float Output(float[][] w, float[] x)
    {
        var b = w[3][0];
        for (var j = 0; j < Hidden; j++) b += MathF.Tanh(Unit(w, x, j)) * w[2][j];
        return b;
    }

    private static float Unit(float[][] w, float[] x, int j)
    {
        var z = w[1][j];
        for (var k = 0; k < Features; k++) z += x[k] * w[0][Features * j + k];
        return z;
    }
}
