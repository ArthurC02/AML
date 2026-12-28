using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

public sealed class OnnxNewsModel : INewsModel, IDisposable
{
    private readonly ModelPair pair;
    private readonly BertWordPiece tokenizer;
    private readonly NerReader reader;
    private readonly InferenceSession? documentRoles;
    private readonly OnnxEventEvidence? evidence;

    public OnnxNewsModel(string directory, string? evidenceDirectory = null)
    {
        var eventLabels = NewsModelDirectory.EventLabels(directory);
        tokenizer = new BertWordPiece(NewsModelDirectory.NerFile(directory, "vocab.txt"));
        using var options = EncoderSession.Options();
        pair = NewsModelDirectory.Open(directory, eventLabels, options);
        try
        {
            reader = new NerReader(pair.Ner, tokenizer, pair.Tags.Length);
            documentRoles = NewsModelDirectory.DocumentRoles(pair, options);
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
    public IEventEvidenceModels? EventEvidence => evidence;

    public bool EventInputFits(string form, string sentence) => EventQuery.Fits(tokenizer, form, sentence);

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        var states = reader.Read(Folded(text), documentRoles is null ? 0 : NewsModelDirectory.HiddenSize(pair.NerRoot));
        var tokens = states.Tokens;
        if (tokens.Count == 0) return [];
        if (documentRoles is not null) DocumentRoles.Apply(documentRoles, DocumentRoles.Groups(TextFolding.NfkcKeepingLength(text), states, pair.Tags), states);
        return NerTags.Spans(NerTags.Decode(states.Probabilities, pair.Tags))
            .Select(x => new TaggedSpan(tokens[x.From].Start, tokens[x.To - 1].End - tokens[x.From].Start, x.Role)).ToList();
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        [.. pairs.Select(p => Event(p.Mention, p.Sentence))];

    private Dictionary<string, float> Event(string mention, string sentence)
    {
        var logits = EncoderSession.Run(pair.Ev, EventQuery.Input(tokenizer, mention, sentence));
        return pair.EventLabels.Select((label, i) => (label, value: 1f / (1f + MathF.Exp(-logits[i])))).ToDictionary(v => v.label, v => v.value, StringComparer.Ordinal);
    }

    public void Dispose()
    {
        pair.Ner.Dispose();
        pair.Ev.Dispose();
        documentRoles?.Dispose();
        evidence?.Dispose();
    }

    internal List<BertWordPiece.Token> Tokens(string text) => tokenizer.Encode(Folded(text));

    private string Folded(string text) => TextFolding.NfkcKeepingLength(text, NewsModelDirectory.Enabled(pair.NerRoot, "aml_ner_ascii_lower"));
}
