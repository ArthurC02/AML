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

    /// <summary>Each in order and checked as it opens; when one fails, those opened are disposed and the failure passes on.</summary>
    internal static T[] OpenAll<T>(IReadOnlyList<Func<T>> factories, Action<T, int>? check = null) where T : IDisposable
    {
        var opened = new List<T>(factories.Count);
        try
        {
            OpenEach(factories, check, opened);
            return [.. opened];
        }
        catch
        {
            opened.ForEach(o => o.Dispose());
            throw;
        }
    }

    private static void OpenEach<T>(IReadOnlyList<Func<T>> factories, Action<T, int>? check, List<T> opened)
    {
        foreach (var open in factories)
        {
            opened.Add(open());
            check?.Invoke(opened[^1], opened.Count - 1);
        }
    }

    internal static float[] Run(InferenceSession session, long[] ids, long[] types) =>
        Run(session, ids, types, results => results[0].AsEnumerable<float>().ToArray());

    internal static float[] Run(InferenceSession session, long[] ids, long[] types, out float[]? hidden, string stateName = "hidden")
    {
        (hidden, var first) = Run(session, ids, types, results =>
            (results.FirstOrDefault(r => r.Name == stateName)?.AsEnumerable<float>().ToArray(), results[0].AsEnumerable<float>().ToArray()));
        return first;
    }

    internal static T Run<T>(InferenceSession session, long[] ids, long[] types, Func<IDisposableReadOnlyCollection<DisposableNamedOnnxValue>, T> read)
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
        return read(results);
    }
}
