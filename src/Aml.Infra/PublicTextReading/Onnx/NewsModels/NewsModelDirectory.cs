using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The opened pair: its directory, the two configurations, the tag order, the two sessions and the models' hashes.</summary>
internal sealed record ModelPair(string Directory, JsonElement NerRoot, JsonElement EvRoot, string[] Tags, InferenceSession Ner, InferenceSession Ev,
    SessionOptions Options, (string Ner, string Event) Hashes);

internal static class NewsModelDirectory
{
    internal const string Ner = "ner", Event = "ev", Model = "model.onnx";

    internal static string NerFile(string directory, string name) => Path.Combine(directory, Ner, name);

    internal static string EventFile(string directory, string name) => Path.Combine(directory, Event, name);

    internal static int CaptionVersion(JsonElement evRoot)
    {
        var version = evRoot.TryGetProperty("aml_event_caption_version", out var caption) ? caption.GetInt32() : 0;
        if (version is not (0 or 1)) throw new InvalidDataException("Unsupported event caption observation version");
        if (version != 0 && Enabled(evRoot, "aml_event_document_context"))
            throw new InvalidDataException("Caption observations cannot be combined with the event context head");
        return version;
    }

    internal static bool Enabled(JsonElement config, string name) => config.TryGetProperty(name, out var value) && value.GetBoolean();

    internal static (InferenceSession? Session, int HiddenSize) LoadDocumentRoles(ModelPair pair)
    {
        var (directory, nerRoot, tags, ner, options) = (pair.Directory, pair.NerRoot, pair.Tags, pair.Ner, pair.Options);
        var roles = nerRoot.GetProperty("aml_ner_document_role_labels").EnumerateArray().Select(x => x.GetString()).ToArray();
        if (RoleLabelsDifferFromTags(roles, tags)) throw new InvalidDataException("Document-role labels differ from the NER tag order");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        if (hidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden")) throw new InvalidDataException("Document roles require encoder hidden states");
        return (new InferenceSession(NerFile(directory, "document-roles.onnx"), options), hidden);
    }

    private static bool RoleLabelsDifferFromTags(string?[] roles, string[] tags) =>
        roles.Length < 2 || tags.Length != 2 * roles.Length - 1 || tags[0] != "O" || !roles.SequenceEqual(tags.Where(t => t.StartsWith("B-", StringComparison.Ordinal)).Select(t => t[2..]).Prepend("O"))
        || !Enumerable.Range(0, roles.Length - 1).All(i => tags[2 * i + 1] == "B-" + roles[i + 1] && tags[2 * i + 2] == "I-" + roles[i + 1]);

    internal static (InferenceSession? Session, int Version, int HiddenSize, int EventHiddenSize) LoadEventContext(ModelPair pair)
    {
        var (directory, evRoot, nerRoot, tags, ner, ev) = (pair.Directory, pair.EvRoot, pair.NerRoot, pair.Tags, pair.Ner, pair.Ev);
        var version = ContextVersion(evRoot);
        if (version is not (1 or 2 or 3)
            || evRoot.GetProperty("aml_event_context_ner_onnx_sha256").GetString() != pair.Hashes.Ner
            || evRoot.GetProperty("aml_event_context_ner_config_sha256").GetString() != CompleteHash(NerFile(directory, "config.json"))
            || evRoot.GetProperty("aml_event_context_ner_vocab_sha256").GetString() != CompleteHash(NerFile(directory, "vocab.txt")))
            throw new InvalidDataException("Event document context requires its matching NER encoder");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        var eventHidden = evRoot.GetProperty("hidden_size").GetInt32();
        if (tags.Length != 15 || hidden <= 0 || eventHidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden") || !ev.OutputMetadata.ContainsKey("pooled"))
            throw new InvalidDataException("Event document context requires encoder representations");
        return (new InferenceSession(EventFile(directory, "event-context.onnx"), pair.Options), version, hidden, eventHidden);
    }

    private static int ContextVersion(JsonElement evRoot) => evRoot.GetProperty("aml_event_context_version").GetInt32();

    // Read from the configurations the models were loaded by, so a part is named exactly when its model was loaded.
    internal static string ModelVersion(ModelPair pair)
    {
        var (directory, hashes) = (pair.Directory, pair.Hashes);
        var eventContext = Enabled(pair.EvRoot, "aml_event_document_context");
        var version = $"ner:{hashes.Ner[..12]}{(Enabled(pair.NerRoot, "aml_ner_ascii_lower") ? ":ascii-lower" : "")} ev:{hashes.Event[..12]}"
            + (CaptionVersion(pair.EvRoot) == 1 ? ":caption-v1" : "");
        if (Enabled(pair.NerRoot, "aml_ner_document_roles")) version += $" roles:{Hash(NerFile(directory, "document-roles.onnx"))}";
        if (eventContext) version += $" context:{Hash(EventFile(directory, "event-context.onnx"))}";
        if (eventContext && ContextVersion(pair.EvRoot) == 3) version += ":context-only";
        return version;
    }

    internal static string[] Labels(string config)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(config));
        var map = doc.RootElement.GetProperty("id2label");
        return [.. Enumerable.Range(0, map.EnumerateObject().Count()).Select(i => map.GetProperty(i.ToString(CultureInfo.InvariantCulture)).GetString()!)];
    }

    private static string Hash(string file) => CompleteHash(file)[..12];

    internal static string CompleteHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
