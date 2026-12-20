using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The paired-evidence models over ONNX Runtime, one input a run and no padding
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in). A run or an output that fails is the port's
/// <see cref="InvalidDataException"/>.</summary>
internal sealed class OnnxEventEvidence : IEventEvidenceModels, IDisposable
{
    internal const int Probabilities = 25, Logits = 26, ParticipantWidth = 2430, EarlierParticipantWidth = 117, OwnerWidth = 122;

    internal sealed record ExpectedModel(string File, string[] Inputs, string[] Outputs);

    private const string HiddenOutput = "hidden", LogitsOutput = "logits", MemberOutput = "member", EmptyOutput = "empty",
        ProbabilityOutput = "probability", ComponentsOutput = "components";

    private static readonly string[] EncoderInputs = ["input_ids", "attention_mask", "token_type_ids"], RowInputs = ["x", "valid"], OwnerInputs = ["features"],
        RowOutputs = [MemberOutput, EmptyOutput], EncoderOutputs = [LogitsOutput];

    // Outputs are read by name; each model must declare exactly these, all float, in any order.
    internal static readonly ExpectedModel[] Models = [
        new(EventEvidenceDirectory.Embedding, EncoderInputs, [HiddenOutput]),
        new(EventEvidenceDirectory.EarlierContext, EncoderInputs, EncoderOutputs),
        new(EventEvidenceDirectory.SubjectReader, EncoderInputs, EncoderOutputs),
        new(EventEvidenceDirectory.CastReader, EncoderInputs, EncoderOutputs),
        new(EventEvidenceDirectory.Participants, RowInputs, RowOutputs),
        new(EventEvidenceDirectory.EarlierParticipants, RowInputs, RowOutputs),
        new(EventEvidenceDirectory.Owner, OwnerInputs, [ProbabilityOutput, ComponentsOutput])];

    private readonly InferenceSession embedding, earlierContext, subjectReader, castReader, participants, earlierParticipants, owner;
    private readonly AdditionNetwork addition;
    private readonly BertWordPiece tokenizer;

    internal OnnxEventEvidence(string directory, (string Ner, string Event) pair, BertWordPiece tokenizer)
    {
        Version = EventEvidenceDirectory.Check(directory, pair);
        this.tokenizer = tokenizer;
        addition = AdditionNetwork.Read(Path.Combine(directory, EventEvidenceDirectory.Addition));
        using var options = EncoderSession.Options();
        var sessions = EncoderSession.OpenAll<InferenceSession>([.. Models.Select(m => (Func<InferenceSession>)(() => new(Path.Combine(directory, m.File), options)))],
            (session, i) => Expect(Models[i], session.InputMetadata.Keys, [.. session.OutputMetadata.Select(o => KeyValuePair.Create(o.Key, o.Value.ElementType))]));
        (embedding, earlierContext, subjectReader, castReader, participants, earlierParticipants, owner) =
            (sessions[0], sessions[1], sessions[2], sessions[3], sessions[4], sessions[5], sessions[6]);
    }

    public string Version { get; }
    public int Classification => tokenizer.Classification;
    public int Separator => tokenizer.Separator;
    public int Unknown => tokenizer.Unknown;
    public float AdditionBar => addition.Bar;

    public IReadOnlyList<TextToken> Tokens(string text) => Guarded(() => TokensOf(text));

    public TokenVectors Vectors(string text) => Guarded(() => VectorsOf(text));

    public float[]? InEarlierContext(string form, string sentence, string earlier) => Guarded(() =>
        EarlierContextInput.Assemble(tokenizer, form, sentence, earlier) is { } input ? EarlierContext(input.Ids, input.Segment) : null);

    internal float[] EarlierContext(int[] ids, int segment) =>
        [.. Encode(earlierContext, ids, segment, Probabilities, LogitsOutput).Select(v => 1f / (1f + MathF.Exp(-v)))];

    public float[] SubjectReader(int[] ids, int segment) => Guarded(() => Encode(subjectReader, ids, segment, Logits, LogitsOutput));

    public float[] CastReader(int[] ids, int segment) => Guarded(() => Encode(castReader, ids, segment, Logits, LogitsOutput));

    public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people) =>
        Guarded(() => ParticipantScores(Rows(rows, occurrences, people, ParticipantWidth), occurrences, people));

    public float[] EarlierParticipants(float[] rows, int occurrences, int people) =>
        Guarded(() => EarlierParticipantScores(Rows(rows, occurrences, people, EarlierParticipantWidth), occurrences * people));

    public float[] Owner(float[] rows, int count) => Guarded(() => OwnerScores(OwnerRows(rows, count), count));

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
    internal static void Expect(ExpectedModel model, IEnumerable<string> inputs, IReadOnlyList<KeyValuePair<string, Type>> outputs)
    {
        Refuse(model, "has no input", model.Inputs.Where(i => !inputs.Contains(i)));
        Refuse(model, "has no output", model.Outputs.Where(o => !outputs.Any(d => d.Key == o)));
        Refuse(model, "has another output", outputs.Select(o => o.Key).Where(o => !model.Outputs.Contains(o)));
        Refuse(model, "has a non-float output", outputs.Where(o => o.Value != typeof(float)).Select(o => o.Key));
    }

    private static void Refuse(ExpectedModel model, string fault, IEnumerable<string> names)
    {
        var found = names.ToList();
        if (found.Count > 0) throw new InvalidDataException($"{model.File} {fault} {string.Join(", ", found)}");
    }

    internal static void CheckRows(int length, int occurrences, int people, int width)
    {
        if (length != occurrences * people * width) throw new InvalidDataException($"The participant model takes {width} values a row");
    }

    internal static void CheckOwnerRows(int length, int count)
    {
        if (length != count * OwnerWidth) throw new InvalidDataException($"The owner model takes {OwnerWidth} features a row");
    }

    internal static float[] Checked(string name, float[] values, int length) =>
        values.Length != length || !values.All(float.IsFinite)
            ? throw new InvalidDataException($"{name} gave {values.Length} values where {length} finite ones were expected") : values;

    // The tokens of the text as given, not folded as the pair's readers fold theirs: what the models were measured on.
    private List<TextToken> TokensOf(string text) => [.. tokenizer.Encode(text).Select(t => new TextToken(t.Id, t.Start, t.End))];

    private TokenVectors VectorsOf(string text)
    {
        var tokens = TokensOf(text);
        var ids = tokens.Select(t => t.Id).ToArray();
        return new TokenVectors(tokens, TokenEmbedding.Vectors(ids, Classification, Separator, x => Encode(embedding, x, x.Length, x.Length * TokenVectors.Width, HiddenOutput)));
    }

    // Token types are 1 from the segment on.
    private static float[] Encode(InferenceSession session, int[] ids, int segment, int length, string output) =>
        EncoderSession.Run(session, [.. ids.Select(i => (long)i)], [.. Enumerable.Range(0, ids.Length).Select(j => j >= segment ? 1L : 0L)],
            results => Output(results, output, length));

    private (float[] Person, float[] None) ParticipantScores(List<NamedOnnxValue> rows, int occurrences, int people)
    {
        using var result = participants.Run(rows);
        return (Output(result, MemberOutput, occurrences * people), Output(result, EmptyOutput, occurrences));
    }

    private float[] EarlierParticipantScores(List<NamedOnnxValue> rows, int length)
    {
        using var result = earlierParticipants.Run(rows);
        return Output(result, MemberOutput, length);
    }

    private static float[] OwnerRows(float[] rows, int count)
    {
        CheckOwnerRows(rows.Length, count);
        return rows;
    }

    private float[] OwnerScores(float[] rows, int count)
    {
        using var result = owner.Run([NamedOnnxValue.CreateFromTensor("features", new DenseTensor<float>(rows, [count, OwnerWidth]))]);
        return Output(result, ProbabilityOutput, count);
    }

    private static List<NamedOnnxValue> Rows(float[] rows, int occurrences, int people, int width)
    {
        CheckRows(rows.Length, occurrences, people, width);
        return [
            NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(rows, [occurrences, people, width])),
            NamedOnnxValue.CreateFromTensor("valid", new DenseTensor<bool>(Enumerable.Repeat(true, occurrences * people).ToArray(), [occurrences, people]))];
    }

    private static float[] Output(IEnumerable<DisposableNamedOnnxValue> results, string name, int length) =>
        Checked(name, results.Single(r => r.Name == name).AsEnumerable<float>().ToArray(), length);
}
