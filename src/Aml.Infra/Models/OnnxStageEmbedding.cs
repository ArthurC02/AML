using System.Security.Cryptography;
using Aml.Core.Screening.Stage;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Tokenizers.HuggingFace.Tokenizer;

namespace Aml.Infra.Models;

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
        foreach (var batch in inputs.Chunk(BatchSize))
        {
            ct.ThrowIfCancellationRequested();
            var tokens = batch.Select(TokenIds).ToArray();
            var length = tokens.Max(t => t.Length);
            var shape = new[] { tokens.Length, length };
            var ids = new DenseTensor<long>(shape);
            var mask = new DenseTensor<long>(shape);
            for (var i = 0; i < tokens.Length; i++)
                for (var j = 0; j < tokens[i].Length; j++)
                {
                    ids[i, j] = tokens[i][j];
                    mask[i, j] = 1;
                }
            NamedOnnxValue[] values = [NamedOnnxValue.CreateFromTensor("input_ids", ids), NamedOnnxValue.CreateFromTensor("attention_mask", mask)];
            using var options = new RunOptions();
            using var stop = ct.Register(() => options.Terminate = true);
            try
            {
                using var output = _session.Run(values, [Output], options);
                var vectors = output.Single().AsTensor<float>();
                if (!vectors.Dimensions.SequenceEqual([tokens.Length, Dimensions]))
                    throw new InvalidDataException("EmbeddingGemma returned an unexpected output shape.");
                for (var i = 0; i < tokens.Length; i++)
                {
                    var vector = new float[Dimensions];
                    for (var j = 0; j < vector.Length; j++) vector[j] = vectors[i, j];
                    var norm = Math.Sqrt(vector.Sum(x => (double)x * x));
                    if (!(norm > 0) || !double.IsFinite(norm)) throw new InvalidDataException("EmbeddingGemma returned an invalid embedding.");
                    for (var j = 0; j < vector.Length; j++) vector[j] = (float)(vector[j] / norm);
                    result.Add(vector);
                }
            }
            catch (OnnxRuntimeException) when (ct.IsCancellationRequested)
            {
                ct.ThrowIfCancellationRequested();
                throw;
            }
        }
        ct.ThrowIfCancellationRequested();
        return result;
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
