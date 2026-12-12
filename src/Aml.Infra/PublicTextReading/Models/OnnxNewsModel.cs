using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Aml.Infra.PublicTextReading.Models;

/// <summary>Normalization, tokens, windows and decoding follow the Python training code, so .NET gives the same spans.</summary>
public sealed class OnnxNewsModel : INewsModel, IDisposable
{
    private const int MaxTokens = 510, Step = 384, EventMaxTokens = 512, EventCrop = 460;
    private const long MentionOpen = 1, MentionClose = 2; // [unused1], [unused2]
    private readonly InferenceSession ner, ev;
    private readonly BertWordPiece tokenizer;
    private readonly string[] tags, eventLabels;
    private readonly bool nerAsciiLower;
    private readonly InferenceSession? documentRoles;
    private readonly int hiddenSize;
    private readonly InferenceSession? eventContext;
    private readonly int eventHiddenSize;
    private readonly int eventContextVersion;
    private readonly int eventCaptionVersion;

    public OnnxNewsModel(string directory)
    {
        using var eventConfig = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "ev", "config.json")));
        var evRoot = eventConfig.RootElement;
        eventCaptionVersion = evRoot.TryGetProperty("aml_event_caption_version", out var caption) ? caption.GetInt32() : 0;
        if (eventCaptionVersion is not (0 or 1)) throw new InvalidDataException("Unsupported event caption observation version");
        if (eventCaptionVersion != 0 && Enabled(evRoot, "aml_event_document_context"))
            throw new InvalidDataException("Caption observations cannot be combined with the event context head");
        var options = OnnxStageClassifier.Options();
        ner = new InferenceSession(Path.Combine(directory, "ner", "model.onnx"), options);
        ev = new InferenceSession(Path.Combine(directory, "ev", "model.onnx"), options);
        tokenizer = new BertWordPiece(Path.Combine(directory, "ner", "vocab.txt"));
        tags = Labels(Path.Combine(directory, "ner", "config.json"));
        using var nerConfig = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "ner", "config.json")));
        var nerRoot = nerConfig.RootElement;
        nerAsciiLower = Enabled(nerRoot, "aml_ner_ascii_lower");
        if (Enabled(nerRoot, "aml_ner_document_roles")) (documentRoles, hiddenSize) = LoadDocumentRoles(directory, nerRoot, options);
        eventLabels = Labels(Path.Combine(directory, "ev", "config.json"));
        if (Enabled(evRoot, "aml_event_document_context"))
            (eventContext, eventContextVersion, hiddenSize, eventHiddenSize) = LoadEventContext(directory, evRoot, nerRoot, options);
        Version = ModelVersion(directory);
    }

    private static bool Enabled(JsonElement config, string name) => config.TryGetProperty(name, out var value) && value.GetBoolean();

    private (InferenceSession Session, int HiddenSize) LoadDocumentRoles(string directory, JsonElement nerRoot, SessionOptions options)
    {
        var roles = nerRoot.GetProperty("aml_ner_document_role_labels").EnumerateArray().Select(x => x.GetString()).ToArray();
        if (RoleLabelsDifferFromTags(roles, tags)) throw new InvalidDataException("Document-role labels differ from the NER tag order");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        if (hidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden")) throw new InvalidDataException("Document roles require encoder hidden states");
        return (new InferenceSession(Path.Combine(directory, "ner", "document-roles.onnx"), options), hidden);
    }

    private static bool RoleLabelsDifferFromTags(string?[] roles, string[] tags) =>
        roles.Length < 2 || tags.Length != 2 * roles.Length - 1 || tags[0] != "O" || !roles.SequenceEqual(tags.Where(t => t.StartsWith("B-", StringComparison.Ordinal)).Select(t => t[2..]).Prepend("O"))
        || !Enumerable.Range(0, roles.Length - 1).All(i => tags[2 * i + 1] == "B-" + roles[i + 1] && tags[2 * i + 2] == "I-" + roles[i + 1]);

    private (InferenceSession Session, int Version, int HiddenSize, int EventHiddenSize) LoadEventContext(
        string directory, JsonElement evRoot, JsonElement nerRoot, SessionOptions options)
    {
        var version = evRoot.GetProperty("aml_event_context_version").GetInt32();
        if (version is not (1 or 2 or 3)
            || evRoot.GetProperty("aml_event_context_ner_onnx_sha256").GetString() != CompleteHash(Path.Combine(directory, "ner", "model.onnx"))
            || evRoot.GetProperty("aml_event_context_ner_config_sha256").GetString() != CompleteHash(Path.Combine(directory, "ner", "config.json"))
            || evRoot.GetProperty("aml_event_context_ner_vocab_sha256").GetString() != CompleteHash(Path.Combine(directory, "ner", "vocab.txt")))
            throw new InvalidDataException("Event document context requires its matching NER encoder");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        var eventHidden = evRoot.GetProperty("hidden_size").GetInt32();
        if (tags.Length != 15 || hidden <= 0 || eventHidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden") || !ev.OutputMetadata.ContainsKey("pooled"))
            throw new InvalidDataException("Event document context requires encoder representations");
        return (new InferenceSession(Path.Combine(directory, "ev", "event-context.onnx"), options), version, hidden, eventHidden);
    }

    private string ModelVersion(string directory)
    {
        var version = $"ner:{Hash(Path.Combine(directory, "ner", "model.onnx"))}{(nerAsciiLower ? ":ascii-lower" : "")} ev:{Hash(Path.Combine(directory, "ev", "model.onnx"))}{(eventCaptionVersion == 1 ? ":caption-v1" : "")}";
        if (documentRoles is not null) version += $" roles:{Hash(Path.Combine(directory, "ner", "document-roles.onnx"))}";
        if (eventContext is not null) version += $" context:{Hash(Path.Combine(directory, "ev", "event-context.onnx"))}";
        if (eventContextVersion == 3) version += ":context-only";
        return version;
    }

    public string Version { get; }
    public bool RequiresDocumentContext => eventContext is not null || eventCaptionVersion != 0;

    private (List<BertWordPiece.Token> Tokens, float[,] Probabilities, float[,]? Hidden) ReadNer(string text, bool needHidden)
    {
        var tokens = Tokens(text);
        // Overlapping windows; each token's label probabilities are averaged over the windows that hold it.
        var probs = new float[tokens.Count, tags.Length];
        var windows = new int[tokens.Count];
        var hidden = needHidden ? new float[tokens.Count, hiddenSize] : null;
        if (tokens.Count == 0) return (tokens, probs, hidden);
        foreach (var (s, e) in Windows(tokens.Count)) ReadWindow(tokens, s, e, probs, windows, hidden);
        Average(probs, windows, tokens.Count, tags.Length);
        if (hidden is not null) Average(hidden, windows, tokens.Count, hiddenSize);
        return (tokens, probs, hidden);
    }

    // Tokens s to e between [CLS] and [SEP]: their label probabilities and hidden states added to the sums.
    private void ReadWindow(List<BertWordPiece.Token> tokens, int s, int e, float[,] probs, int[] windows, float[,]? hidden)
    {
        var ids = new long[e - s + 2];
        ids[0] = tokenizer.Classification; ids[^1] = tokenizer.Separator;
        for (var i = s; i < e; i++) ids[i - s + 1] = tokens[i].Id;
        var logits = Run(ner, ids, new long[ids.Length], out var states);
        for (var i = s; i < e; i++) { Softmax(logits, (i - s + 1) * tags.Length, tags.Length, probs, i); windows[i]++; }
        if (hidden is not null) AddWindowStates(hidden, states, s, e, ids.Length, hiddenSize);
    }

    internal static void AddWindowStates(float[,] hidden, float[]? states, int s, int e, int length, int width)
    {
        if (states is null || states.Length != length * width) throw new InvalidDataException("Invalid encoder hidden states");
        for (var i = s; i < e; i++) AddRow(hidden, i, states, (i - s + 1) * width, width);
    }

    private static void AddRow(float[,] sums, int row, float[] values, int offset, int width)
    {
        for (var j = 0; j < width; j++) sums[row, j] += values[offset + j];
    }

    internal static void Average(float[,] sums, int[] windows, int rows, int columns)
    {
        for (var i = 0; i < rows; i++) DivideRow(sums, i, windows[i], columns);
    }

    private static void DivideRow(float[,] sums, int row, int count, int columns)
    {
        for (var j = 0; j < columns; j++) sums[row, j] /= count;
    }

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        var (tokens, probs, hidden) = ReadNer(text, documentRoles is not null);
        if (tokens.Count == 0) return [];
        if (hidden is not null) ApplyDocumentRoles(text, tokens, probs, hidden);
        return Spans(Decode(probs, tags))
            .Select(x => new TaggedSpan(tokens[x.From].Start, tokens[x.To - 1].End - tokens[x.From].Start, x.Role)).ToList();
    }

    private void ApplyDocumentRoles(string text, List<BertWordPiece.Token> tokens, float[,] probs, float[,] hidden)
    {
        var (groups, features, mask) = RoleGroups(Normalize(text), tokens, probs, hidden, tags);
        if (groups.Count == 0) return;
        using var result = documentRoles!.Run([
            NamedOnnxValue.CreateFromTensor("features", new DenseTensor<float>(features.Cast<float>().ToArray(), new[] { groups.Count, features.GetLength(1), features.GetLength(2) })),
            NamedOnnxValue.CreateFromTensor("mask", new DenseTensor<float>(mask.Cast<float>().ToArray(), new[] { groups.Count, mask.GetLength(1) }))]);
        var values = result[0].AsEnumerable<float>().ToArray();
        if (values.Length != groups.Count * (1 + tags.Length / 2) || values.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid document-role logits");
        ApplyRoleBiases(probs, groups, values);
    }

    /// <summary>The most probable tag sequence in which every I- follows a B- or I- of its role, not the best tag per token.</summary>
    internal static string[] Decode(float[,] probs, string[] tags)
    {
        int n = probs.GetLength(0), k = tags.Length;
        var score = new double[k];
        var back = new int[n, k];
        for (var j = 0; j < k; j++) score[j] = Allowed(tags, -1, j) ? Math.Log(Math.Max(probs[0, j], 1e-9)) : double.NegativeInfinity;
        for (var t = 1; t < n; t++) score = ViterbiStep(score, probs, t, tags, back);
        var path = new string[n];
        var last = 0;
        for (var j = 1; j < k; j++) last = score[j] > score[last] ? j : last;
        for (var t = n - 1; t >= 0; t--) { path[t] = tags[last]; last = t > 0 ? back[t, last] : last; }
        return path;
    }

    // The best score of each tag at token t, and in `back` the tag before it on that path.
    private static double[] ViterbiStep(double[] score, float[,] probs, int t, string[] tags, int[,] back)
    {
        var next = new double[tags.Length];
        for (var j = 0; j < tags.Length; j++)
        {
            var (best, arg) = BestBefore(score, tags, j);
            next[j] = best + Math.Log(Math.Max(probs[t, j], 1e-9));
            back[t, j] = arg;
        }
        return next;
    }

    // A tag may follow another (from: -1 at the start) unless it is an I- that does not continue a B- or I- of its role.
    private static bool Allowed(string[] tags, int from, int to) => !tags[to].StartsWith("I-", StringComparison.Ordinal)
        || (from >= 0 && tags[from] != "O" && tags[from][2..] == tags[to][2..]);

    internal static (double Best, int Arg) BestBefore(double[] score, string[] tags, int to)
    {
        var (best, arg) = (double.NegativeInfinity, 0);
        for (var i = 0; i < tags.Length; i++) (best, arg) = Allowed(tags, i, to) && score[i] > best ? (score[i], i) : (best, arg);
        return (best, arg);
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
        var caption = eventCaptionVersion == 1 ? EventCaption(text) : null;
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)EventFromSentence(p.Mention, p.Sentence, caption)).ToList();
    }

    private Dictionary<string, float> EventFromSentence(string mention, string sentence, string? caption)
    {
        var (ids, types) = EventInput(mention, sentence);
        if (eventCaptionVersion == 1) (ids, types) = CaptionObservation(ids, types, caption, mention);
        var logits = Run(ev, ids, types);
        return EventProbabilities(i => logits[i]);
    }

    private List<IReadOnlyDictionary<string, float>> EventsInDocument(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        if (pairs.Count == 0) return [];
        // ponytail: the document is encoded again for every event batch; share one immutable encoding if latency matters.
        var (tokens, probabilities, hidden) = ReadNer(text, true);
        var document = new EncodedDocument(Normalize(text), tokens, probabilities, hidden!);
        return pairs.Select(pair => (IReadOnlyDictionary<string, float>)EventInDocument(pair.Mention, pair.Sentence, document)).ToList();
    }

    private Dictionary<string, float> EventInDocument(string rawMention, string sentence, EncodedDocument document)
    {
        var mention = Normalize(rawMention);
        var values = Anchored(document.ContextsOf(mention), document.Normalized, mention, sentence);
        var (ids, types) = EventInput(rawMention, sentence);
        var logits = Run(ev, ids, types, out var pooled, "pooled");
        if (pooled is null || pooled.Length != eventHiddenSize) throw new InvalidDataException("Invalid event query representation");
        var bias = ContextBias(pooled, values);
        if (bias.Length != eventLabels.Length || logits.Length != eventLabels.Length || bias.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Invalid event context logits");
        return EventProbabilities(i => eventContextVersion == 3 ? bias[i] : logits[i] + bias[i]);
    }

    // From version 2 each context row carries the query sentence's anchor flags.
    private float[,] Anchored(float[,] values, string normalized, string mention, string sentence)
    {
        if (eventContextVersion < 2) return values;
        var flags = EventAnchors(normalized, mention, Normalize(sentence));
        if (flags.GetLength(0) != values.GetLength(0)) throw new InvalidDataException("Query anchors differ from the source mention contexts");
        return WithAnchors(values, flags);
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

    // The source document as the NER encoder read it once, and each mention's contexts in it.
    private sealed class EncodedDocument(string normalized, List<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden)
    {
        private readonly Dictionary<string, float[,]> contexts = new(StringComparer.Ordinal);

        public string Normalized => normalized;

        public float[,] ContextsOf(string mention)
        {
            if (contexts.TryGetValue(mention, out var values)) return values;
            values = EventContexts(normalized, mention, tokens, probabilities, hidden);
            contexts.Add(mention, values);
            return values;
        }
    }

    internal static float[,] WithAnchors(float[,] values, float[,] flags)
    {
        var augmented = new float[values.GetLength(0), values.GetLength(1) + 3];
        for (var i = 0; i < values.GetLength(0); i++) WriteAnchoredRow(augmented, values, flags, i);
        return augmented;
    }

    private static void WriteAnchoredRow(float[,] augmented, float[,] values, float[,] flags, int i)
    {
        for (var j = 0; j < values.GetLength(1); j++) augmented[i, j] = values[i, j];
        for (var j = 0; j < 3; j++) augmented[i, values.GetLength(1) + j] = flags[i, j];
    }

    // The markers say which of the people named the question is about.
    private (long[] Ids, long[] Types) EventInput(string mention, string sentence)
    {
        mention = Normalize(mention); sentence = Normalize(sentence);
        var at = Math.Max(sentence.IndexOf(mention, StringComparison.Ordinal), 0);
        var from = Math.Max(0, Math.Min(at - EventCrop / 2, sentence.Length - EventCrop));
        var crop = sentence.Substring(from, Math.Min(EventCrop, sentence.Length - from));
        var first = tokenizer.Encode(mention).Select(t => (long)t.Id).ToList();
        var pieces = mention.Length == 0 ? [crop] : crop.Split(mention, StringSplitOptions.None);
        var second = tokenizer.Encode(pieces[0]).Select(t => (long)t.Id).ToList();
        for (var k = 1; k < pieces.Length; k++)
        {
            second.Add(MentionOpen); second.AddRange(first); second.Add(MentionClose);
            second.AddRange(tokenizer.Encode(pieces[k]).Select(t => (long)t.Id));
        }
        var ids = new List<long>(EventMaxTokens) { tokenizer.Classification };
        ids.AddRange(first); ids.Add(tokenizer.Separator);
        var segment = ids.Count;
        ids.AddRange(second.Take(Math.Max(0, EventMaxTokens - 1 - segment))); ids.Add(tokenizer.Separator);
        return ([.. ids], [.. Enumerable.Range(0, ids.Count).Select(i => i < segment ? 0L : 1L)]);
    }

    internal static string? EventCaption(string text)
    {
        var normalized = Normalize(text);
        var match = Regex.Match(normalized, @"^[ \t\u3000]*主[ \t\u3000\r\n]*文[ \t\u3000]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        return match.Success && match.Index > 0 ? normalized[..match.Index] : null;
    }

    internal static (long[] Ids, long[] Types) CaptionObservation(long[] ids, long[] types, string? caption, string mention)
    {
        if (ids.Length >= EventMaxTokens) return (ids, types);
        mention = Normalize(mention);
        var marker = caption is null || mention.Length == 0 ? 5L : caption.Contains(mention, StringComparison.Ordinal) ? 3L : 4L;
        return ([.. ids, marker], [.. types, 1L]);
    }

    public void Dispose()
    {
        ner.Dispose();
        ev.Dispose();
        documentRoles?.Dispose();
        eventContext?.Dispose();
    }

    internal List<BertWordPiece.Token> Tokens(string text) => tokenizer.Encode(Normalize(text, nerAsciiLower));

    /// <inheritdoc cref="TextFolding.NfkcKeepingLength"/>
    internal static string Normalize(string text, bool asciiLower = false) => TextFolding.NfkcKeepingLength(text, asciiLower);

    internal static IEnumerable<(int Start, int End)> Windows(int n)
    {
        var starts = new List<int>();
        for (var s = 0; s <= Math.Max(n - MaxTokens, 0); s += Step) starts.Add(s);
        if (starts[^1] + MaxTokens < n) starts.Add(n - MaxTokens);
        return starts.Select(s => (s, Math.Min(s + MaxTokens, n)));
    }

    // A span opens at a B- or at an I- that continues no span, and runs over the I- of its role that follow.
    internal static IEnumerable<(int From, int To, string Role)> Spans(IReadOnlyList<string> tags)
    {
        var spans = new List<(int From, int To, string Role)>();
        for (var from = NextOpening(tags, 0); from < tags.Count; from = NextOpening(tags, spans[^1].To))
        {
            var role = tags[from][2..];
            spans.Add((from, SpanEnd(tags, from + 1, role), role));
        }
        return spans;
    }

    private static int NextOpening(IReadOnlyList<string> tags, int i)
    {
        while (i < tags.Count && !tags[i].StartsWith("B-", StringComparison.Ordinal) && !tags[i].StartsWith("I-", StringComparison.Ordinal)) i++;
        return i;
    }

    private static int SpanEnd(IReadOnlyList<string> tags, int i, string role)
    {
        while (i < tags.Count && tags[i].StartsWith("I-", StringComparison.Ordinal) && tags[i][2..] == role) i++;
        return i;
    }

    private static float[] Run(InferenceSession session, long[] ids, long[] types) => Run(session, ids, types, out _);

    private static float[] Run(InferenceSession session, long[] ids, long[] types, out float[]? hidden, string stateName = "hidden")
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

    internal static (List<List<(int From, int To)>> Groups, float[,,] Features, float[,] Mask) RoleGroups(
        string text, IReadOnlyList<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden, string[] labels)
    {
        var greedy = Enumerable.Range(0, tokens.Count).Select(i => labels[Enumerable.Range(0, labels.Length).MaxBy(j => probabilities[i, j])]).ToArray();
        var groups = Spans(greedy).GroupBy(s => text[tokens[s.From].Start..tokens[s.To - 1].End], StringComparer.Ordinal)
            .Select(g => g.Select(s => (s.From, s.To)).ToList()).ToList();
        var count = groups.Count == 0 ? 0 : groups.Max(g => g.Count);
        var size = hidden.GetLength(1);
        var roleCount = labels.Length / 2;
        var features = new float[groups.Count, count, size + 1 + roleCount];
        var mask = new float[groups.Count, count];
        for (var g = 0; g < groups.Count; g++) AddGroupFeatures(features, mask, g, groups[g], hidden, probabilities, size, roleCount);
        return (groups, features, mask);
    }

    private static void AddGroupFeatures(float[,,] features, float[,] mask, int g, List<(int From, int To)> group, float[,] hidden, float[,] probabilities,
        int size, int roleCount)
    {
        for (var m = 0; m < group.Count; m++)
        {
            mask[g, m] = 1;
            AddMentionFeatures(features, g, m, group[m], hidden, probabilities, size, roleCount);
        }
    }

    internal static void AddMentionFeatures(float[,,] features, int g, int m, (int From, int To) mention, float[,] hidden, float[,] probabilities,
        int size, int roleCount)
    {
        var values = MentionMeans(hidden, probabilities, mention.From, mention.To, size, roleCount, 0);
        for (var j = 0; j < values.Length; j++) features[g, m, j] += values[j];
    }

    // Over tokens a to b, the means of the first `size` hidden states, of the O probability and of each role's B- plus I-
    // probability, followed by `extra` zeros.
    private static float[] MentionMeans(float[,] hidden, float[,] probabilities, int a, int b, int size, int roleCount, int extra)
    {
        var values = new float[size + 1 + roleCount + extra];
        for (var i = a; i < b; i++) AddTokenShare(values, hidden, probabilities, i, b - a, size, roleCount);
        return values;
    }

    private static void AddTokenShare(float[] values, float[,] hidden, float[,] probabilities, int i, int count, int size, int roleCount)
    {
        for (var j = 0; j < size; j++) values[j] += hidden[i, j] / count;
        values[size] += probabilities[i, 0] / count;
        for (var j = 0; j < roleCount; j++) values[size + j + 1] += (probabilities[i, 2 * j + 1] + probabilities[i, 2 * j + 2]) / count;
    }

    internal static void ApplyRoleBiases(float[,] probabilities, List<List<(int From, int To)>> groups, float[] biases)
    {
        var classes = probabilities.GetLength(1);
        var logits = new float[classes];
        for (var g = 0; g < groups.Count; g++) ApplyGroupBias(probabilities, groups[g], biases, g, logits);
    }

    private static void ApplyGroupBias(float[,] probabilities, List<(int From, int To)> group, float[] biases, int g, float[] logits)
    {
        foreach (var mention in group) ApplyRoleBias(probabilities, mention, biases, g, logits);
    }

    // `logits` is the caller's buffer of one row.
    internal static void ApplyRoleBias(float[,] probabilities, (int From, int To) mention, float[] biases, int g, float[] logits)
    {
        for (var i = mention.From; i < mention.To; i++) ApplyTokenBias(probabilities, i, biases, g, logits);
    }

    private static void ApplyTokenBias(float[,] probabilities, int i, float[] biases, int g, float[] logits)
    {
        var classes = probabilities.GetLength(1);
        for (var j = 0; j < classes; j++) logits[j] = MathF.Log(Math.Max(probabilities[i, j], 1e-9f)) + biases[g * (1 + classes / 2) + (j + 1) / 2];
        var max = logits.Max();
        var total = logits.Sum(v => MathF.Exp(v - max));
        for (var j = 0; j < classes; j++) probabilities[i, j] = MathF.Exp(logits[j] - max) / total;
    }

    internal static float[,] EventContexts(string text, string mention, IReadOnlyList<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden)
    {
        var size = hidden.GetLength(1);
        var contexts = new List<float[]> { ContextFeature(hidden, probabilities, 0, Math.Min(256, tokens.Count), true) };
        contexts.AddRange(Occurrences(text, mention).Select(o => Covering(tokens, o.Start, o.End)).Where(c => c.From < c.To)
            .Select(c => ContextFeature(hidden, probabilities, c.From, c.To, false)));
        var output = new float[contexts.Count, size + 10];
        for (var i = 0; i < contexts.Count; i++) SetRow(output, i, contexts[i]);
        return output;
    }

    // The mention means of the seven roles, then whether the tokens are the document's head; zeros over no tokens.
    private static float[] ContextFeature(float[,] hidden, float[,] probabilities, int a, int b, bool header)
    {
        var values = MentionMeans(hidden, probabilities, a, b, hidden.GetLength(1), 7, 2);
        if (a == b) return values;
        values[^2] = header ? 1 : 0;
        values[^1] = header ? 0 : 1;
        return values;
    }

    private static void SetRow(float[,] matrix, int row, float[] values)
    {
        for (var j = 0; j < matrix.GetLength(1); j++) matrix[row, j] = values[j];
    }

    internal static (int From, int To) Covering(IReadOnlyList<BertWordPiece.Token> tokens, int start, int end) =>
        (FirstEndingAfter(tokens, start), FirstStartingAtOrAfter(tokens, end));

    private static int FirstEndingAfter(IReadOnlyList<BertWordPiece.Token> tokens, int start)
    {
        int lo = 0, hi = tokens.Count;
        while (lo < hi) { var m = (lo + hi) / 2; (lo, hi) = tokens[m].End <= start ? (m + 1, hi) : (lo, m); }
        return lo;
    }

    private static int FirstStartingAtOrAfter(IReadOnlyList<BertWordPiece.Token> tokens, int end)
    {
        int lo = 0, hi = tokens.Count;
        while (lo < hi) { var m = (lo + hi) / 2; (lo, hi) = tokens[m].Start < end ? (m + 1, hi) : (lo, m); }
        return lo;
    }

    internal static float[,] EventAnchors(string text, string mention, string sentence)
    {
        var mentions = Occurrences(text, mention);
        var flags = new float[mentions.Count + 1, 3];
        foreach (var (start, end) in Occurrences(text, sentence)) MarkAnchors(flags, mentions, start, end);
        return flags;
    }

    private static List<(int Start, int End)> Occurrences(string text, string value)
    {
        var spans = new List<(int, int)>();
        for (var at = value.Length == 0 ? -1 : text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            spans.Add((at, at + value.Length));
        return spans;
    }

    private enum Placement { Inside, Before, After, Across }

    private static Placement Place((int Start, int End) mention, int start, int end) =>
        mention.Start >= start && mention.End <= end ? Placement.Inside
        : mention.End <= start ? Placement.Before
        : mention.Start >= end ? Placement.After
        : Placement.Across;

    // Row i + 1 is mention i; columns: inside, last before, first after.
    internal static void MarkAnchors(float[,] flags, List<(int Start, int End)> mentions, int start, int end)
    {
        int before = 0, after = 0;
        for (var i = 0; i < mentions.Count; i++)
        {
            var place = Place(mentions[i], start, end);
            flags[i + 1, 0] = place == Placement.Inside ? 1 : flags[i + 1, 0];
            before = place == Placement.Before ? i + 1 : before;
            after = place == Placement.After && after == 0 ? i + 1 : after;
        }
        if (before != 0) flags[before, 1] = 1;
        if (after != 0) flags[after, 2] = 1;
    }

    private static void Softmax(float[] logits, int offset, int count, float[,] sums, int row)
    {
        var max = float.MinValue;
        for (var j = 0; j < count; j++) max = Math.Max(max, logits[offset + j]);
        var total = 0f;
        for (var j = 0; j < count; j++) total += MathF.Exp(logits[offset + j] - max);
        for (var j = 0; j < count; j++) sums[row, j] += MathF.Exp(logits[offset + j] - max) / total;
    }

    private static string[] Labels(string config)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(config));
        var map = doc.RootElement.GetProperty("id2label");
        return [.. Enumerable.Range(0, map.EnumerateObject().Count()).Select(i => map.GetProperty(i.ToString(CultureInfo.InvariantCulture)).GetString()!)];
    }

    private static string Hash(string file) => CompleteHash(file)[..12];

    private static string CompleteHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
