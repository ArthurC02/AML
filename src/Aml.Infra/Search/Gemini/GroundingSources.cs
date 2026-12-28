using System.Text.Json;
using Aml.Core.Search;

namespace Aml.Infra.Search.Gemini;

internal static class GroundingSources
{
    public static (List<(string? Link, string? Title)> Sources, string? Suggestions) Read(JsonElement root, int count)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Malformed();
        if (Field(Field(root, "promptFeedback", JsonValueKind.Object), "blockReason", JsonValueKind.String) is { } reason)
            throw new WebSearchRejectedException($"Gemini blocked the query ({GeminiFailures.Code(reason.GetString())}).");
        if (Field(root, "candidates", JsonValueKind.Array) is not { } candidates || candidates.GetArrayLength() == 0)
            throw new WebSearchUnavailableException("Gemini answered no candidate.");
        var candidate = candidates[0];
        if (candidate.ValueKind != JsonValueKind.Object) throw Malformed();
        var finish = Field(candidate, "finishReason", JsonValueKind.String)?.GetString();
        var metadata = Field(candidate, "groundingMetadata", JsonValueKind.Object);
        var suggestions = Field(Field(metadata, "searchEntryPoint", JsonValueKind.Object), "renderedContent", JsonValueKind.String)?.GetString();
        List<JsonElement> pages = [.. Items(Field(metadata, "groundingChunks", JsonValueKind.Array)).Select(Web).OfType<JsonElement>()];
        if (pages.Count == 0 && finish is not (null or "STOP" or "MAX_TOKENS"))
            throw new WebSearchUnavailableException($"Gemini's answer ended {GeminiFailures.Code(finish)} without sources.");
        return ([.. pages.Take(count).Select(p => (Text(Field(p, "uri", JsonValueKind.String)), Text(Field(p, "title", JsonValueKind.String))))], suggestions);
    }

    private static JsonElement? Web(JsonElement chunk) => chunk.ValueKind == JsonValueKind.Object ? Field(chunk, "web", JsonValueKind.Object) : throw Malformed();

    private static JsonElement? Field(JsonElement? parent, string name, JsonValueKind kind)
    {
        if (parent is not { } p || !p.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == kind ? value : throw Malformed();
    }

    private static IEnumerable<JsonElement> Items(JsonElement? array) => array?.EnumerateArray() ?? Enumerable.Empty<JsonElement>();

    private static string? Text(JsonElement? value) => value?.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    private static WebSearchUnavailableException Malformed() => new("Gemini's answer is not of its documented shape.");
}
