using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal sealed record ModelPair(string Directory, JsonElement NerRoot, string[] Tags, string[] EventLabels, InferenceSession Ner, InferenceSession Ev,
    (string Ner, string Event) Hashes);

internal static class NewsModelDirectory
{
    internal const string Ner = "ner", Event = "ev", Model = "model.onnx";

    private static readonly string[] InputsBeyondTheSentence = ["aml_event_document_context", "aml_event_caption_version"];

    internal static string NerFile(string directory, string name) => Path.Combine(directory, Ner, name);

    internal static string EventFile(string directory, string name) => Path.Combine(directory, Event, name);

    internal static bool Enabled(JsonElement config, string name) => config.TryGetProperty(name, out var value) && value.GetBoolean();

    internal static string[] EventLabels(string directory)
    {
        var config = Config(EventFile(directory, "config.json"));
        if (InputsBeyondTheSentence.Any(name => config.TryGetProperty(name, out var value) && value.ToString() is not ("0" or "False")))
            throw new InvalidDataException("The event model must read sentences alone");
        return Labels(config);
    }

    private static JsonElement Config(string file)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(file));
        return config.RootElement.Clone();
    }

    internal static ModelPair Open(string directory, string[] eventLabels, SessionOptions options)
    {
        string ner = NerFile(directory, Model), ev = EventFile(directory, Model);
        var nerRoot = Config(NerFile(directory, "config.json"));
        var tags = Labels(nerRoot);
        var hashes = (CompleteHash(ner), CompleteHash(ev));
        var sessions = EncoderSession.OpenAll<InferenceSession>([() => new(ner, options), () => new(ev, options)]);
        return new(directory, nerRoot, tags, eventLabels, sessions[0], sessions[1], hashes);
    }

    internal static InferenceSession? DocumentRoles(ModelPair pair, SessionOptions options)
    {
        if (!Enabled(pair.NerRoot, "aml_ner_document_roles")) return null;
        var roles = pair.NerRoot.GetProperty("aml_ner_document_role_labels").EnumerateArray().Select(x => x.GetString()).ToArray();
        if (RoleLabelsDifferFromTags(roles, pair.Tags)) throw new InvalidDataException("Document-role labels differ from the NER tag order");
        if (HiddenSize(pair.NerRoot) <= 0 || !pair.Ner.OutputMetadata.ContainsKey("hidden")) throw new InvalidDataException("Document roles require encoder hidden states");
        return new(NerFile(pair.Directory, "document-roles.onnx"), options);
    }

    internal static int HiddenSize(JsonElement config) => config.GetProperty("hidden_size").GetInt32();

    private static bool RoleLabelsDifferFromTags(string?[] roles, string[] tags) =>
        roles.Length < 2 || tags.Length != 2 * roles.Length - 1 || tags[0] != "O" || !roles.SequenceEqual(tags.Where(t => t.StartsWith("B-", StringComparison.Ordinal)).Select(t => t[2..]).Prepend("O"))
        || !Enumerable.Range(0, roles.Length - 1).All(i => tags[2 * i + 1] == "B-" + roles[i + 1] && tags[2 * i + 2] == "I-" + roles[i + 1]);

    internal static string ModelVersion(ModelPair pair)
    {
        var version = $"ner:{pair.Hashes.Ner[..12]}{(Enabled(pair.NerRoot, "aml_ner_ascii_lower") ? ":ascii-lower" : "")} ev:{pair.Hashes.Event[..12]}";
        return Enabled(pair.NerRoot, "aml_ner_document_roles") ? version + $" roles:{CompleteHash(NerFile(pair.Directory, "document-roles.onnx"))[..12]}" : version;
    }

    private static string[] Labels(JsonElement config)
    {
        var map = config.GetProperty("id2label");
        return [.. Enumerable.Range(0, map.EnumerateObject().Count()).Select(i => map.GetProperty(i.ToString(CultureInfo.InvariantCulture)).GetString()!)];
    }

    internal static string CompleteHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
