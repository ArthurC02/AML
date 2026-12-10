using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.Models;

/// <summary>
/// The page judgment's language model (external-sources.md#page-judgment): one /api/chat call on the stage reader's Ollama
/// endpoint with the measured prompt (Models/page-judgment-prompt.txt) and a JSON schema the answer must follow. Only the
/// page text is sent; the Core splits a long page (<see cref="PageJudgments.JudgeAsync"/>), nothing is cut here. A call that
/// fails or times out (the client's Timeout or the call's own limit), and a reply that cannot be read or holds an unknown
/// category or kind, is no answer: null, never a default label. Infra has no logger: <paramref name="failed"/> is told the
/// kind of each failure (TimeoutException, HttpRequestException, IOException, InvalidDataException for a reply that cannot be read), never
/// its message, which may quote the reply.
/// </summary>
/// <param name="http">A client whose BaseAddress is the Ollama endpoint and whose Timeout is one call's timeout.</param>
public sealed class OllamaPageJudge(HttpClient http, string model, Action<string>? failed = null) : IPageJudge
{
    internal static readonly string Prompt = OllamaStageReader.LoadPrompt("page-judgment-prompt.txt");

    private static readonly string PromptHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Prompt)))[..12];

    private static readonly Dictionary<string, PageCategory> Categories = Names<PageCategory>();
    private static readonly Dictionary<string, PagePartyKind> Kinds = Names<PagePartyKind>();

    public string Version { get; } = VersionOf(model);

    /// <summary>A judgment's version with this model: its name and the first 12 hex digits of the prompt's SHA-256.</summary>
    public static string VersionOf(string model) => $"{model}:{PromptHash}";

    public async Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
    {
        string reply;
        try
        {
            reply = await OllamaStageReader.PostChatAsync(http, Body(text), timeout, "The language model did not judge the page in time", ct).ConfigureAwait(false);
        }
        catch (Exception e) when ((e is TimeoutException or HttpRequestException or IOException) && !ct.IsCancellationRequested)
        {
            failed?.Invoke(e.GetType().Name);
            return null;
        }
        PageJudgeAnswer? answer;
        try
        {
            answer = Parse(reply);
        }
        catch (InvalidDataException)
        {
            answer = null;
        }
        if (answer is null) failed?.Invoke(nameof(InvalidDataException));
        return answer;
    }

    internal JsonObject Body(string text) =>
        OllamaStageReader.ChatBody(model, Prompt.Replace("{{TEXT}}", text, StringComparison.Ordinal), Schema(), contextTokens: 16384, answerTokens: 1024);

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("category", "organised", "parties"),
        ["properties"] = new JsonObject
        {
            ["category"] = Choice([.. Categories.Keys.Where(k => k != "NONE"), "NONE"]),
            ["organised"] = new JsonObject { ["type"] = "boolean" },
            ["parties"] = new JsonObject
            {
                ["type"] = "array",
                ["maxItems"] = PageJudgments.MaxParties,
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["required"] = new JsonArray("name", "kind"),
                    ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" }, ["kind"] = Choice(Kinds.Keys) },
                },
            },
        },
    };

    internal static PageJudgeAnswer? Parse(string reply)
    {
        var content = OllamaStageReader.ReadMessageContent(reply);
        using var inner = Json(content);
        if (inner is null) return null;
        var root = inner.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("category", out var c) || c.ValueKind != JsonValueKind.String || !Categories.TryGetValue(c.GetString()!, out var category)
            || !root.TryGetProperty("organised", out var o) || o.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !root.TryGetProperty("parties", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        var parties = new List<PageParty>();
        foreach (var p in list.EnumerateArray())
        {
            if (Party(p) is not { } party) return null;
            parties.Add(party);
        }
        return new(category, o.GetBoolean(), parties);
    }

    // The model's content as JSON; none when it is not JSON (no answer).
    private static JsonDocument? Json(string content)
    {
        try
        {
            return JsonDocument.Parse(content);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A party as the model names it: an object of a name and one of the kinds; none in any other form.
    private static PageParty? Party(JsonElement p) =>
        p.ValueKind != JsonValueKind.Object
        || !p.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
        || !p.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || !Kinds.TryGetValue(k.GetString()!, out var kind)
            ? null : new(name.GetString()!, kind);

    // The names as the Case's JSON writes them (SNAKE_CASE_UPPER), in the enum's order (the schema lists NONE last).
    private static Dictionary<string, T> Names<T>() where T : struct, Enum =>
        Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()), StringComparer.Ordinal);

    private static JsonObject Choice(IEnumerable<string> choices) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(s => (JsonNode)s)]) };
}
