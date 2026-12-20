using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>Normalization, tokens, windows and decoding follow the Python training code, so .NET gives the same spans.</summary>
public sealed class OnnxNewsModel : INewsModel, IDisposable
{
    private readonly InferenceSession ner, ev;
    private readonly BertWordPiece tokenizer;
    private readonly string[] tags, eventLabels;
    private readonly NerReader reader;
    private readonly InferenceSession? documentRoles, eventContext;
    private readonly OnnxEventEvidence? evidence;
    private readonly int eventHiddenSize, eventContextVersion, eventCaptionVersion;

    /// <param name="evidenceDirectory">The opt-in paired evidence's models (watchlist-and-adverse-information.md#paired-evidence-opt-in).</param>
    public OnnxNewsModel(string directory, string? evidenceDirectory = null)
    {
        using var eventConfig = JsonDocument.Parse(File.ReadAllText(NewsModelDirectory.EventFile(directory, "config.json")));
        var evRoot = eventConfig.RootElement;
        eventCaptionVersion = NewsModelDirectory.CaptionVersion(evRoot);
        // Refused from the configuration alone (it is what RequiresDocumentContext reads once loaded), before any session opens.
        if (evidenceDirectory is not null && (eventCaptionVersion != 0 || NewsModelDirectory.Enabled(evRoot, "aml_event_document_context")))
            throw new InvalidDataException("Paired evidence needs an event model that reads sentences alone");
        var options = EncoderSession.Options();
        var pair = EncoderSession.OpenAll<InferenceSession>([
            () => new(NewsModelDirectory.NerFile(directory, NewsModelDirectory.Model), options),
            () => new(NewsModelDirectory.EventFile(directory, NewsModelDirectory.Model), options)]);
        (ner, ev) = (pair[0], pair[1]);
        try
        {
            tokenizer = new BertWordPiece(NewsModelDirectory.NerFile(directory, "vocab.txt"));
            tags = NewsModelDirectory.Labels(NewsModelDirectory.NerFile(directory, "config.json"));
            using var nerConfig = JsonDocument.Parse(File.ReadAllText(NewsModelDirectory.NerFile(directory, "config.json")));
            var nerRoot = nerConfig.RootElement;
            var nerAsciiLower = NewsModelDirectory.Enabled(nerRoot, "aml_ner_ascii_lower");
            var hashes = (Ner: NewsModelDirectory.CompleteHash(NewsModelDirectory.NerFile(directory, NewsModelDirectory.Model)),
                Event: NewsModelDirectory.CompleteHash(NewsModelDirectory.EventFile(directory, NewsModelDirectory.Model)));
            var opened = new ModelPair(directory, nerRoot, evRoot, tags, ner, ev, options, hashes);
            (documentRoles, var hiddenSize) = NewsModelDirectory.Enabled(nerRoot, "aml_ner_document_roles")
                ? NewsModelDirectory.LoadDocumentRoles(opened) : (null, 0);
            eventLabels = NewsModelDirectory.Labels(NewsModelDirectory.EventFile(directory, "config.json"));
            (eventContext, eventContextVersion, hiddenSize, eventHiddenSize) = NewsModelDirectory.Enabled(evRoot, "aml_event_document_context")
                ? NewsModelDirectory.LoadEventContext(opened) : (null, 0, hiddenSize, 0);
            reader = new NerReader(ner, tokenizer, tags.Length, hiddenSize, nerAsciiLower);
            evidence = evidenceDirectory is null ? null : new OnnxEventEvidence(evidenceDirectory, hashes, tokenizer);
            Version = NewsModelDirectory.ModelVersion(opened) + (evidence is null ? "" : $" evidence:{evidence.Version}");
        }
        catch
        {
            // Whatever opened before the failure is closed.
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
        var (tokens, probs, hidden) = reader.Read(text, documentRoles is not null);
        if (tokens.Count == 0) return [];
        if (hidden is not null) DocumentRoles.Apply(documentRoles!, Normalize(text), tokens, probs, hidden, tags);
        return NerTags.Spans(NerTags.Decode(probs, tags))
            .Select(x => new TaggedSpan(tokens[x.From].Start, tokens[x.To - 1].End - tokens[x.From].Start, x.Role)).ToList();
    }

    // One pair per run: padded batches are slower on a CPU (watchlist-and-adverse-information.md#news-models).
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
        var (ids, types) = EventQuery.Input(tokenizer, mention, sentence);
        if (eventCaptionVersion == 1) (ids, types) = EventQuery.CaptionObservation(ids, types, caption, mention);
        var logits = EncoderSession.Run(ev, ids, types);
        return EventProbabilities(i => logits[i]);
    }

    private List<IReadOnlyDictionary<string, float>> EventsInDocument(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        if (pairs.Count == 0) return [];
        // ponytail: the document is encoded again for every event batch; share one immutable encoding if latency matters.
        var (tokens, probabilities, hidden) = reader.Read(text, true);
        var document = new EncodedDocument(Normalize(text), tokens, probabilities, hidden!);
        return pairs.Select(pair => (IReadOnlyDictionary<string, float>)EventInDocument(pair.Mention, pair.Sentence, document)).ToList();
    }

    private Dictionary<string, float> EventInDocument(string rawMention, string sentence, EncodedDocument document)
    {
        var mention = Normalize(rawMention);
        var values = QueryAnchors.Anchored(eventContextVersion, document.ContextsOf(mention), document.Normalized, mention, sentence);
        var (ids, types) = EventQuery.Input(tokenizer, rawMention, sentence);
        var logits = EncoderSession.Run(ev, ids, types, out var pooled, "pooled");
        if (pooled is null || pooled.Length != eventHiddenSize) throw new InvalidDataException("Invalid event query representation");
        var bias = ContextBias(pooled, values);
        if (bias.Length != eventLabels.Length || logits.Length != eventLabels.Length || bias.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid event context logits");
        return EventProbabilities(i => eventContextVersion == 3 ? bias[i] : logits[i] + bias[i]);
    }

    private float[] ContextBias(float[] pooled, float[,] values)
    {
        var mask = Enumerable.Repeat(1f, values.GetLength(0)).ToArray();
        using var result = eventContext!.Run([
            NamedOnnxValue.CreateFromTensor("query", new DenseTensor<float>(pooled, new[] { 1, eventHiddenSize })),
            NamedOnnxValue.CreateFromTensor("contexts", new DenseTensor<float>(values.Cast<float>().ToArray(), new[] { 1, values.GetLength(0), values.GetLength(1) })),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<float>(mask, new[] { 1, mask.Length }))]);
        return result[0].AsEnumerable<float>().ToArray();
    }

    private Dictionary<string, float> EventProbabilities(Func<int, float> logit) =>
        eventLabels.Select((label, i) => (label, value: 1f / (1f + MathF.Exp(-logit(i))))).ToDictionary(v => v.label, v => v.value, StringComparer.Ordinal);

    public void Dispose()
    {
        ner.Dispose();
        ev.Dispose();
        documentRoles?.Dispose();
        eventContext?.Dispose();
        evidence?.Dispose();
    }

    internal List<BertWordPiece.Token> Tokens(string text) => reader.Tokens(text);

    /// <inheritdoc cref="TextFolding.NfkcKeepingLength"/>
    internal static string Normalize(string text, bool asciiLower = false) => TextFolding.NfkcKeepingLength(text, asciiLower);
}
