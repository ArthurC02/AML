using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx;

internal static class EncoderSession
{
    /// Half the cores, idle threads sleeping: the fastest setting measured (watchlist-and-adverse-information.md#three-readers).
    internal static SessionOptions Options()
    {
        var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return options;
    }

    internal static float[] Run(InferenceSession session, long[] ids, long[] types) => Run(session, ids, types, out _);

    internal static float[] Run(InferenceSession session, long[] ids, long[] types, out float[]? hidden, string stateName = "hidden")
    {
        var shape = new[] { 1, ids.Length };
        var mask = new long[ids.Length];
        Array.Fill(mask, 1L);
        using var results = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(types, shape)),
        ]);
        hidden = results.FirstOrDefault(r => r.Name == stateName)?.AsEnumerable<float>().ToArray();
        return results[0].AsEnumerable<float>().ToArray();
    }
}
