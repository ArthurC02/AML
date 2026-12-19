using System.Security.Cryptography;
using System.Text.Json;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The paired-evidence directory and its manifest (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class EventEvidenceDirectory
{
    internal const string Embedding = "embedding.onnx", EarlierContext = "earlier-context.onnx", SubjectReader = "subject-reader.onnx",
        CastReader = "cast-reader.onnx", Participants = "participants.onnx", EarlierParticipants = "earlier-participants.onnx", Owner = "owner.onnx",
        Addition = "addition.json", Manifest = "evidence.json";

    internal static readonly string[] Files = [Embedding, EarlierContext, SubjectReader, CastReader, Participants, EarlierParticipants, Owner, Addition];

    /// <summary>Every file, and the pair's two models' complete SHA-256, against the manifest's hashes; the manifest's digest.</summary>
    internal static string Check(string directory, (string Ner, string Event) pair)
    {
        var manifestPath = Path.Combine(directory, Manifest);
        if (!File.Exists(manifestPath)) throw new InvalidDataException($"The event evidence directory has no {Manifest}");
        var bytes = File.ReadAllBytes(manifestPath);
        using var manifest = Parse(bytes);
        var root = manifest.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{Manifest} is not a JSON object");
        foreach (var file in Files) CheckFile(directory, file, Expected(root, "files", file));
        Compare($"{NewsModelDirectory.Ner}/{NewsModelDirectory.Model}", pair.Ner, Expected(root, "pair", NewsModelDirectory.Ner));
        Compare($"{NewsModelDirectory.Event}/{NewsModelDirectory.Model}", pair.Event, Expected(root, "pair", NewsModelDirectory.Event));
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];
    }

    private static JsonDocument Parse(byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{Manifest} is not JSON: {e.Message}", e);
        }
    }

    private static string Expected(JsonElement root, string section, string name) =>
        root.TryGetProperty(section, out var part) && part.ValueKind == JsonValueKind.Object && part.TryGetProperty(name, out var hash)
            && hash.ValueKind == JsonValueKind.String ? hash.GetString()! : throw new InvalidDataException($"{Manifest} gives no SHA-256 for {section}.{name}");

    private static void CheckFile(string directory, string name, string expected)
    {
        var path = Path.Combine(directory, name);
        if (!File.Exists(path)) throw new InvalidDataException($"{name} is missing");
        Compare(name, NewsModelDirectory.CompleteHash(path), expected);
    }

    private static void Compare(string name, string actual, string expected)
    {
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{name} has SHA-256 {actual}; {Manifest} gives {expected}");
    }
}
