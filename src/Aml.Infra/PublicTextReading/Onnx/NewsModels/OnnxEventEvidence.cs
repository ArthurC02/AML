using Aml.Core.PublicTextReading.NewsModels.Asking;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The paired-evidence models over ONNX Runtime, one input a run and no padding
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in). A run or an output that fails is the port's
/// <see cref="InvalidDataException"/>.</summary>
internal sealed class OnnxEventEvidence : IEventEvidenceModels, IDisposable
{
    internal const int Probabilities = 25, Logits = 26, ParticipantWidth = 2430, EarlierParticipantWidth = 117, OwnerWidth = 122;
    private static readonly string[] EncoderInputs = ["input_ids", "attention_mask", "token_type_ids"], RowInputs = ["x", "valid"], OwnerInputs = ["features"];
    private readonly InferenceSession embedding, earlierContext, subjectReader, castReader, participants, earlierParticipants, owner;
    private readonly AdditionNetwork addition;
    private readonly BertWordPiece tokenizer;

    internal OnnxEventEvidence(string directory, string pairDirectory, BertWordPiece tokenizer)
    {
        Version = EventEvidenceDirectory.Check(directory, pairDirectory);
        this.tokenizer = tokenizer;
        addition = AdditionNetwork.Read(Path.Combine(directory, EventEvidenceDirectory.Addition));
        using var options = EncoderSession.Options();
        var opened = new List<InferenceSession>();
        InferenceSession Open(string name, string[] inputs, int outputs, string? output = null)
        {
            var session = new InferenceSession(Path.Combine(directory, name), options);
            opened.Add(session);
            Expect(name, session, inputs, outputs, output);
            return session;
        }
        try
        {
            embedding = Open(EventEvidenceDirectory.Embedding, EncoderInputs, 1);
            earlierContext = Open(EventEvidenceDirectory.EarlierContext, EncoderInputs, 1);
            subjectReader = Open(EventEvidenceDirectory.SubjectReader, EncoderInputs, 1);
            castReader = Open(EventEvidenceDirectory.CastReader, EncoderInputs, 1);
            participants = Open(EventEvidenceDirectory.Participants, RowInputs, 2);
            earlierParticipants = Open(EventEvidenceDirectory.EarlierParticipants, RowInputs, 1);
            owner = Open(EventEvidenceDirectory.Owner, OwnerInputs, 1, "probability");
        }
        catch
        {
            opened.ForEach(s => s.Dispose());
            throw;
        }
    }

    public string Version { get; }
    public int Classification => tokenizer.Classification;
    public int Separator => tokenizer.Separator;
    public int Unknown => tokenizer.Unknown;
    public float AdditionBar => addition.Bar;

    public IReadOnlyList<TextToken> Tokens(string text) => Guarded(() => TokensOf(text));

    public TokenVectors Vectors(string text) => Guarded(() =>
    {
        var tokens = TokensOf(text);
        var ids = tokens.Select(t => t.Id).ToArray();
        return new TokenVectors(tokens, TokenEmbedding.Vectors(ids, Classification, Separator, x => Encode(embedding, x, x.Length, x.Length * TokenVectors.Width)));
    });

    public float[]? InEarlierContext(string form, string sentence, string earlier) => Guarded(() =>
        EarlierContextInput.Assemble(tokenizer, form, sentence, earlier) is { } input ? EarlierContext(input.Ids, input.Segment) : null);

    internal float[] EarlierContext(int[] ids, int segment) =>
        [.. Encode(earlierContext, ids, segment, Probabilities).Select(v => 1f / (1f + MathF.Exp(-v)))];

    public float[] SubjectReader(int[] ids, int segment) => Guarded(() => Encode(subjectReader, ids, segment, Logits));

    public float[] CastReader(int[] ids, int segment) => Guarded(() => Encode(castReader, ids, segment, Logits));

    public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people) => Guarded(() =>
    {
        using var result = participants.Run(Rows(rows, occurrences, people, ParticipantWidth));
        return (Output(result[0], occurrences * people), Output(result[1], occurrences));
    });

    public float[] EarlierParticipants(float[] rows, int occurrences, int people) => Guarded(() =>
    {
        using var result = earlierParticipants.Run(Rows(rows, occurrences, people, EarlierParticipantWidth));
        return Output(result[0], occurrences * people);
    });

    public float[] Owner(float[] rows, int count) => Guarded(() =>
    {
        if (rows.Length != count * OwnerWidth) throw new InvalidDataException($"The owner model takes {OwnerWidth} features a row");
        using var result = owner.Run([NamedOnnxValue.CreateFromTensor("features", new DenseTensor<float>(rows, [count, OwnerWidth]))]);
        return Output(result.Single(r => r.Name == "probability"), count);
    });

    public float Addition(float[] features) => Guarded(() => addition.Score(features));

    public void Dispose()
    {
        embedding.Dispose();
        earlierContext.Dispose();
        subjectReader.Dispose();
        castReader.Dispose();
        participants.Dispose();
        earlierParticipants.Dispose();
        owner.Dispose();
    }

    /// <summary>Any failure of a run or of reading its outputs as <see cref="InvalidDataException"/>, the exception kept inside;
    /// running out of memory and a cancellation pass as they are.</summary>
    internal static T Guarded<T>(Func<T> run)
    {
        try
        {
            return run();
        }
        catch (Exception e) when (e is not (InvalidDataException or OutOfMemoryException or OperationCanceledException))
        {
            throw new InvalidDataException("An event evidence model failed: " + e.Message, e);
        }
    }

    // A model exported with other inputs or outputs fails the load, naming its file, rather than every reading.
    private static void Expect(string name, InferenceSession session, string[] inputs, int outputs, string? output)
    {
        var missing = inputs.Where(i => !session.InputMetadata.ContainsKey(i)).ToList();
        if (missing.Count > 0) throw new InvalidDataException($"{name} has no input {string.Join(", ", missing)}");
        if (session.OutputMetadata.Count < outputs || session.OutputMetadata.Values.Take(outputs).Any(m => m.ElementType != typeof(float)))
            throw new InvalidDataException($"{name} needs {outputs} float output(s)");
        if (output is not null && !session.OutputMetadata.ContainsKey(output)) throw new InvalidDataException($"{name} has no output {output}");
    }

    private List<TextToken> TokensOf(string text) => [.. tokenizer.Encode(text).Select(t => new TextToken(t.Id, t.Start, t.End))];

    // Token types are 1 from the segment on; the whole input is attended.
    private static float[] Encode(InferenceSession session, int[] ids, int segment, int length)
    {
        int[] shape = [1, ids.Length];
        DenseTensor<long> Tensor(Func<int, long> value) => new(Enumerable.Range(0, ids.Length).Select(value).ToArray(), shape);
        using var result = session.Run([
            NamedOnnxValue.CreateFromTensor("input_ids", Tensor(j => ids[j])),
            NamedOnnxValue.CreateFromTensor("attention_mask", Tensor(_ => 1)),
            NamedOnnxValue.CreateFromTensor("token_type_ids", Tensor(j => j >= segment ? 1 : 0))]);
        return Output(result[0], length);
    }

    private static List<NamedOnnxValue> Rows(float[] rows, int occurrences, int people, int width)
    {
        if (rows.Length != occurrences * people * width) throw new InvalidDataException($"The participant model takes {width} values a row");
        return [
            NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(rows, [occurrences, people, width])),
            NamedOnnxValue.CreateFromTensor("valid", new DenseTensor<bool>(Enumerable.Repeat(true, occurrences * people).ToArray(), [occurrences, people]))];
    }

    private static float[] Output(DisposableNamedOnnxValue value, int length)
    {
        var values = value.AsEnumerable<float>().ToArray();
        if (values.Length != length || !values.All(float.IsFinite))
            throw new InvalidDataException($"{value.Name} gave {values.Length} values where {length} finite ones were expected");
        return values;
    }
}
