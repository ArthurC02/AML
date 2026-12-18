using System.Security.Cryptography;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Tokenizers.HuggingFace.Tokenizer;

namespace Aml.Infra.PublicTextReading.Onnx.StageModels;

/// <summary>The measured EmbeddingGemma ONNX export and its Hugging Face tokenizer (THIRD-PARTY-NOTICES.md).</summary>
public sealed class OnnxStageEmbedding : IStageEmbedding, IDisposable
{
    private const int MaxTokens = 256, Dimensions = 768, BatchSize = 16;
    private const string Output = "sentence_embedding";
    private readonly Tokenizer _tokenizer;
    private readonly InferenceSession _session;

    public OnnxStageEmbedding(string directory)
    {
        var tokenizer = CheckedFile(Path.Combine(directory, "tokenizer.json"), "4dda02faaf32bc91031dc8c88457ac272b00c1016cc679757d1c441b248b9c47");
        var model = CheckedFile(Path.Combine(directory, "onnx", "model.onnx"), "ea91fd315a7c152d427d231746f0f811a1ac93beaba656abfdf2b24e091265e4");
        _ = CheckedFile(Path.Combine(directory, "onnx", "model.onnx_data"), "ef835ae565d8695236652475903078e8ed794c7c35faf1164d78ec3238e8a88d");
        _tokenizer = Tokenizer.FromFile(tokenizer);
        try
        {
            _session = new InferenceSession(model);
        }
        catch
        {
            _tokenizer.Dispose();
            throw;
        }
    }

    public IReadOnlyList<float[]> Embed(IReadOnlyList<string> inputs, CancellationToken ct)
    {
        var result = new List<float[]>(inputs.Count);
        foreach (var batch in inputs.Chunk(BatchSize)) EmbedBatch(batch, result, ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private void EmbedBatch(string[] batch, List<float[]> result, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tokens = batch.Select(TokenIds).ToArray();
        var (ids, mask) = Inputs(tokens);
        NamedOnnxValue[] values = [NamedOnnxValue.CreateFromTensor("input_ids", ids), NamedOnnxValue.CreateFromTensor("attention_mask", mask)];
        using var options = new RunOptions();
        using var stop = ct.Register(() => options.Terminate = true);
        try
        {
            using var output = _session.Run(values, [Output], options);
            AddEmbeddings(output.Single().AsTensor<float>(), tokens.Length, result);
        }
        catch (OnnxRuntimeException) when (ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw;
        }
    }

    // A batch's input: each input's token ids in its row, padded with zeros to the longest, and the attention mask marking the
    // ids written.
    internal static (DenseTensor<long> Ids, DenseTensor<long> Mask) Inputs(long[][] tokens)
    {
        var length = tokens.Max(t => t.Length);
        var shape = new[] { tokens.Length, length };
        var ids = new DenseTensor<long>(shape);
        var mask = new DenseTensor<long>(shape);
        for (var i = 0; i < tokens.Length; i++) WriteRow(ids, mask, i, tokens[i]);
        return (ids, mask);
    }

    private static void WriteRow(DenseTensor<long> ids, DenseTensor<long> mask, int row, long[] tokens)
    {
        for (var j = 0; j < tokens.Length; j++)
        {
            ids[row, j] = tokens[j];
            mask[row, j] = 1;
        }
    }

    // The batch's output, one embedding a row of `count`, each scaled to unit length and appended to `result` in order.
    internal static void AddEmbeddings(Tensor<float> vectors, int count, List<float[]> result)
    {
        if (!vectors.Dimensions.SequenceEqual([count, Dimensions]))
            throw new InvalidDataException("EmbeddingGemma returned an unexpected output shape.");
        for (var i = 0; i < count; i++) result.Add(UnitVector(vectors, i));
    }

    // One row of the output scaled to unit length; a row of no length, or not finite, is refused.
    internal static float[] UnitVector(Tensor<float> vectors, int row)
    {
        var vector = new float[Dimensions];
        for (var j = 0; j < vector.Length; j++) vector[j] = vectors[row, j];
        var norm = Math.Sqrt(vector.Sum(x => (double)x * x));
        if (!(norm > 0) || !double.IsFinite(norm)) throw new InvalidDataException("EmbeddingGemma returned an invalid embedding.");
        for (var j = 0; j < vector.Length; j++) vector[j] = (float)(vector[j] / norm);
        return vector;
    }

    internal long[] TokenIds(string input)
    {
        var ids = _tokenizer.Encode(input, true).Single().Ids;
        // The measured template has one leading and one trailing special token. The 256-token limit includes both.
        return ids.Count <= MaxTokens ? [.. ids.Select(id => (long)id)] : [.. ids.Take(MaxTokens - 1).Select(id => (long)id), ids[^1]];
    }

    private static string CheckedFile(string path, string expected)
    {
        using var stream = File.OpenRead(path);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The configured {Path.GetFileName(path)} is not the measured EmbeddingGemma file.");
        return path;
    }

    public void Dispose()
    {
        _session.Dispose();
        _tokenizer.Dispose();
    }
}
