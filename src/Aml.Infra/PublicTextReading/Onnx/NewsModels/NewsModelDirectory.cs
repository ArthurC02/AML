using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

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

    internal static (InferenceSession? Session, int HiddenSize) LoadDocumentRoles(
        string directory, JsonElement nerRoot, string[] tags, InferenceSession ner, SessionOptions options)
    {
        var roles = nerRoot.GetProperty("aml_ner_document_role_labels").EnumerateArray().Select(x => x.GetString()).ToArray();
        if (RoleLabelsDifferFromTags(roles, tags)) throw new InvalidDataException("Document-role labels differ from the NER tag order");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        if (hidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden")) throw new InvalidDataException("Document roles require encoder hidden states");
        return (new InferenceSession(NerFile(directory, "document-roles.onnx"), options), hidden);
    }

    private static bool RoleLabelsDifferFromTags(string?[] roles, string[] tags) =>
        roles.Length < 2 || tags.Length != 2 * roles.Length - 1 || tags[0] != "O" || !roles.SequenceEqual(tags.Where(t => t.StartsWith("B-", StringComparison.Ordinal)).Select(t => t[2..]).Prepend("O"))
        || !Enumerable.Range(0, roles.Length - 1).All(i => tags[2 * i + 1] == "B-" + roles[i + 1] && tags[2 * i + 2] == "I-" + roles[i + 1]);

    internal static (InferenceSession? Session, int Version, int HiddenSize, int EventHiddenSize) LoadEventContext(
        string directory, JsonElement evRoot, JsonElement nerRoot, string[] tags, InferenceSession ner, InferenceSession ev, SessionOptions options, string nerHash)
    {
        var version = evRoot.GetProperty("aml_event_context_version").GetInt32();
        if (version is not (1 or 2 or 3)
            || evRoot.GetProperty("aml_event_context_ner_onnx_sha256").GetString() != nerHash
            || evRoot.GetProperty("aml_event_context_ner_config_sha256").GetString() != CompleteHash(NerFile(directory, "config.json"))
            || evRoot.GetProperty("aml_event_context_ner_vocab_sha256").GetString() != CompleteHash(NerFile(directory, "vocab.txt")))
            throw new InvalidDataException("Event document context requires its matching NER encoder");
        var hidden = nerRoot.GetProperty("hidden_size").GetInt32();
        var eventHidden = evRoot.GetProperty("hidden_size").GetInt32();
        if (tags.Length != 15 || hidden <= 0 || eventHidden <= 0 || !ner.OutputMetadata.ContainsKey("hidden") || !ev.OutputMetadata.ContainsKey("pooled"))
            throw new InvalidDataException("Event document context requires encoder representations");
        return (new InferenceSession(EventFile(directory, "event-context.onnx"), options), version, hidden, eventHidden);
    }

    internal static string ModelVersion(string directory, (string Ner, string Event) pair, bool nerAsciiLower, int eventCaptionVersion, bool documentRoles,
        bool eventContext, int eventContextVersion)
    {
        var version = $"ner:{pair.Ner[..12]}{(nerAsciiLower ? ":ascii-lower" : "")} ev:{pair.Event[..12]}{(eventCaptionVersion == 1 ? ":caption-v1" : "")}";
        if (documentRoles) version += $" roles:{Hash(NerFile(directory, "document-roles.onnx"))}";
        if (eventContext) version += $" context:{Hash(EventFile(directory, "event-context.onnx"))}";
        if (eventContextVersion == 3) version += ":context-only";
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
