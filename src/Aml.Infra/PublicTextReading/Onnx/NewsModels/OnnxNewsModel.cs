using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

public sealed class OnnxNewsModel : INewsModel, IDisposable
{
    private readonly ModelPair pair;
    private readonly BertWordPiece tokenizer;
    private readonly string[] eventLabels;
    private readonly NerReader reader;
    private readonly InferenceSession? documentRoles, eventContext;
    private readonly OnnxEventEvidence? evidence;
    private readonly int eventCaptionVersion;

    public OnnxNewsModel(string directory, string? evidenceDirectory = null)
    {
        var eventConfig = NewsModelDirectory.Config(NewsModelDirectory.EventFile(directory, "config.json"));
        eventCaptionVersion = NewsModelDirectory.CaptionVersion(eventConfig);
        if (evidenceDirectory is not null && (eventCaptionVersion != 0 || NewsModelDirectory.Enabled(eventConfig, "aml_event_document_context")))
            throw new InvalidDataException("Paired evidence needs an event model that reads sentences alone");
        tokenizer = new BertWordPiece(NewsModelDirectory.NerFile(directory, "vocab.txt"));
        eventLabels = NewsModelDirectory.Labels(NewsModelDirectory.EventFile(directory, "config.json"));
        pair = NewsModelDirectory.Open(directory, eventConfig);
        reader = new NerReader(pair.Ner, tokenizer, pair.Tags.Length);
        try
        {
            documentRoles = NewsModelDirectory.DocumentRoles(pair);
            eventContext = NewsModelDirectory.EventContext(pair);
            evidence = evidenceDirectory is null ? null : new OnnxEventEvidence(evidenceDirectory, pair.Hashes, tokenizer);
            Version = NewsModelDirectory.ModelVersion(pair) + (evidence is null ? "" : $" evidence:{evidence.Version}");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string Version { get; }
    public bool RequiresDocumentContext => eventContext is not null || eventCaptionVersion != 0;
    public IEventEvidenceModels? EventEvidence => evidence;

    public Func<string, string, bool>? EventInputFits => RequiresDocumentContext ? null : Fits;

    private bool Fits(string form, string sentence) => EventQuery.Fits(tokenizer, form, sentence);

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        var states = reader.Read(Folded(text), documentRoles is null ? 0 : NewsModelDirectory.HiddenSize(pair.NerRoot));
        var tokens = states.Tokens;
        if (tokens.Count == 0) return [];
        if (documentRoles is not null) DocumentRoles.Apply(documentRoles, DocumentRoles.Groups(TextFolding.NfkcKeepingLength(text), states, pair.Tags), states);
        return NerTags.Spans(NerTags.Decode(states.Probabilities, pair.Tags))
            .Select(x => new TaggedSpan(tokens[x.From].Start, tokens[x.To - 1].End - tokens[x.From].Start, x.Role)).ToList();
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        if (RequiresDocumentContext) throw new InvalidOperationException("This event model requires the source document");
        return Events(string.Empty, pairs);
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        eventContext is null ? EventsFromSentences(text, pairs) : EventsInDocument(text, pairs);

    private List<IReadOnlyDictionary<string, float>> EventsFromSentences(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var caption = eventCaptionVersion == 1 ? EventQuery.EventCaption(text) : null;
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)EventFromSentence(p.Mention, p.Sentence, caption)).ToList();
    }

    private Dictionary<string, float> EventFromSentence(string mention, string sentence, string? caption)
    {
        var query = EventQuery.Input(tokenizer, mention, sentence);
        if (eventCaptionVersion == 1) query = EventQuery.CaptionObservation(query, caption, mention);
        var logits = EncoderSession.Run(pair.Ev, query);
        return EventProbabilities(i => logits[i]);
    }

    private List<IReadOnlyDictionary<string, float>> EventsInDocument(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        if (pairs.Count == 0) return [];
        var document = new EncodedDocument(TextFolding.NfkcKeepingLength(text), reader.Read(Folded(text), NewsModelDirectory.HiddenSize(pair.NerRoot)));
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)EventInDocument(p.Mention, p.Sentence, document)).ToList();
    }

    private Dictionary<string, float> EventInDocument(string rawMention, string sentence, EncodedDocument document)
    {
        var mention = TextFolding.NfkcKeepingLength(rawMention);
        var version = NewsModelDirectory.ContextVersion(pair.EvRoot);
        var values = document.ContextsOf(mention);
        if (version >= 2) values = QueryAnchors.WithAnchors(values, QueryAnchors.EventAnchors(document.Normalized, mention, sentence));
        var (logits, pooled) = EncoderSession.RunWithState(pair.Ev, EventQuery.Input(tokenizer, rawMention, sentence), "pooled");
        if (pooled is null || pooled.Length != NewsModelDirectory.HiddenSize(pair.EvRoot)) throw new InvalidDataException("Invalid event query representation");
        var bias = ContextBias(pooled, values);
        if (bias.Length != eventLabels.Length || logits.Length != eventLabels.Length || bias.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid event context logits");
        return EventProbabilities(i => version == 3 ? bias[i] : logits[i] + bias[i]);
    }

    private float[] ContextBias(float[] pooled, float[,] values)
    {
        var mask = Enumerable.Repeat(1f, values.GetLength(0)).ToArray();
        using var result = eventContext!.Run([
            NamedOnnxValue.CreateFromTensor("query", new DenseTensor<float>(pooled, new[] { 1, pooled.Length })),
            NamedOnnxValue.CreateFromTensor("contexts", new DenseTensor<float>(values.Cast<float>().ToArray(), new[] { 1, values.GetLength(0), values.GetLength(1) })),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<float>(mask, new[] { 1, mask.Length }))]);
        return result[0].AsEnumerable<float>().ToArray();
    }

    private Dictionary<string, float> EventProbabilities(Func<int, float> logit) =>
        eventLabels.Select((label, i) => (label, value: 1f / (1f + MathF.Exp(-logit(i))))).ToDictionary(v => v.label, v => v.value, StringComparer.Ordinal);

    public void Dispose()
    {
        pair.Ner.Dispose();
        pair.Ev.Dispose();
        documentRoles?.Dispose();
        eventContext?.Dispose();
        evidence?.Dispose();
    }

    internal List<BertWordPiece.Token> Tokens(string text) => tokenizer.Encode(Folded(text));

    private string Folded(string text) => TextFolding.NfkcKeepingLength(text, NewsModelDirectory.Enabled(pair.NerRoot, "aml_ner_ascii_lower"));
}
