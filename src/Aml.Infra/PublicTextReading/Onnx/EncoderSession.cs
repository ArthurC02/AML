using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx;

internal readonly record struct EncoderInput(long[] Ids, long[] Types);

internal static class EncoderSession
{
    internal static SessionOptions Options()
    {
        var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return options;
    }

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

    internal static (float[] Logits, float[]? State) RunWithState(InferenceSession session, EncoderInput input, string stateName) =>
        Run(session, input, results =>
            (results[0].AsEnumerable<float>().ToArray(), results.FirstOrDefault(r => r.Name == stateName)?.AsEnumerable<float>().ToArray()));

    internal static float[] Run(InferenceSession session, EncoderInput input) =>
        Run(session, input, results => results[0].AsEnumerable<float>().ToArray());

    internal static T Run<T>(InferenceSession session, EncoderInput input, Func<IDisposableReadOnlyCollection<DisposableNamedOnnxValue>, T> read)
    {
        var shape = new[] { 1, input.Ids.Length };
        var mask = new long[input.Ids.Length];
        Array.Fill(mask, 1L);
        using var results = session.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(input.Ids, shape)),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, shape)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(input.Types, shape)),
        ]);
        return read(results);
    }
}
