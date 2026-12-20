using System.Text.Json;
using Aml.Core.Search;

namespace Aml.Infra.Search.Gemini;

internal static class GroundingSources
{
    public const int MaxSnippetLength = 300;

    // Every value is read only after its kind is checked (Field), so an answer of another shape is unavailable, never
    // another exception.
    public static (List<(string? Link, string? Title, string? Snippet)> Sources, string? Suggestions) Read(JsonElement root, int count)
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
        var webChunks = WebChunks(metadata);
        if (webChunks.Count == 0)
            return finish is null or "STOP" or "MAX_TOKENS" ? ([], suggestions) : throw new WebSearchUnavailableException($"Gemini's answer ended {GeminiFailures.Code(finish)} without sources.");
        var cited = new Dictionary<int, List<string>>();
        foreach (var support in Items(Field(metadata, "groundingSupports", JsonValueKind.Array))) Cite(support, cited);
        // count 0 or below: none
        return ([.. webChunks.Take(count).Select(c => Source(c.Web, cited.GetValueOrDefault(c.Index)))], suggestions);
    }

    // By their index among all chunks: the index the supports cite. A source that is not a web page (an image, a map place)
    // is no result.
    private static List<(int Index, JsonElement Web)> WebChunks(JsonElement? metadata) =>
        [.. Items(Field(metadata, "groundingChunks", JsonValueKind.Array)).Select((chunk, i) => (Index: i, Web: Web(chunk)))
            .Where(c => c.Web is not null).Select(c => (c.Index, c.Web!.Value))];

    private static JsonElement? Web(JsonElement chunk) => chunk.ValueKind == JsonValueKind.Object ? Field(chunk, "web", JsonValueKind.Object) : throw Malformed();

    private static (string? Link, string? Title, string? Snippet) Source(JsonElement web, List<string>? texts) =>
        (Text(Field(web, "uri", JsonValueKind.String)), Text(Field(web, "title", JsonValueKind.String)),
            texts is null ? null : Aml.Core.SharedKernel.TextCleaning.TextCharacters.Head(string.Join(" ", texts), MaxSnippetLength));

    private static void Cite(JsonElement support, Dictionary<int, List<string>> cited)
    {
        if (support.ValueKind != JsonValueKind.Object) throw Malformed();
        var text = Field(Field(support, "segment", JsonValueKind.Object), "text", JsonValueKind.String)?.GetString();
        foreach (var chunk in Items(Field(support, "groundingChunkIndices", JsonValueKind.Array)).Select(ChunkIndex)) Cite(cited, chunk, text);
    }

    // An index must be a whole number; one that names no chunk cites nothing.
    private static int ChunkIndex(JsonElement index) =>
        index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var i) ? i : throw Malformed();

    private static void Cite(Dictionary<int, List<string>> cited, int chunk, string? text)
    {
        if (text is not { Length: > 0 }) return;
        if (!cited.TryGetValue(chunk, out var texts)) cited[chunk] = texts = [];
        if (!texts.Contains(text)) texts.Add(text);
    }

    private static JsonElement? Field(JsonElement? parent, string name, JsonValueKind kind) =>
        parent is not { } p || !p.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == kind ? value : throw Malformed();

    private static IEnumerable<JsonElement> Items(JsonElement? array) => array?.EnumerateArray() ?? Enumerable.Empty<JsonElement>();

    // Absent when nothing is left, so no cut of it is ever blank.
    private static string? Text(JsonElement? value) => value?.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    private static WebSearchUnavailableException Malformed() => new("Gemini's answer is not of its documented shape.");
}
