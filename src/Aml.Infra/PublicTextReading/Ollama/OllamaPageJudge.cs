using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Infra.PublicTextReading.Ollama;

public sealed class OllamaPageJudge(HttpClient http, string model, Action<string>? failed = null) : IPageJudge
{
    internal static readonly string Prompt = OllamaChat.LoadPrompt("page-judgment-prompt.txt");

    private static readonly string PromptHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Prompt)))[..12];

    private static readonly Dictionary<string, PageCategory> Categories = Names<PageCategory>();
    private static readonly Dictionary<string, PagePartyKind> Kinds = Names<PagePartyKind>();
    private static readonly TokenLimits Limits = new(16384, 1024);

    private readonly OllamaChat chat = new(http, model);

    public string Version { get; } = VersionOf(model);

    public static string VersionOf(string model) => $"{model}:{PromptHash}";

    public async Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct)
    {
        string reply;
        try
        {
            reply = await chat.PostAsync(Body(text), timeout, "The language model did not judge the page in time", ct).ConfigureAwait(false);
        }
        catch (Exception e) when ((e is TimeoutException or HttpRequestException or IOException) && !ct.IsCancellationRequested)
        {
            failed?.Invoke(e.GetType().Name);
            return null;
        }
        var answer = Readable(reply);
        if (answer is null) failed?.Invoke(nameof(InvalidDataException));
        return answer;
    }

    private static PageJudgeAnswer? Readable(string reply)
    {
        try
        {
            return Parse(reply);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    internal JsonObject Body(string text) =>
        chat.Body(OllamaChat.Fill(Prompt, ("TEXT", "| " + text.ReplaceLineEndings("\n| "))), Schema(), Limits);

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("category", "organised", "parties"),
        ["properties"] = new JsonObject
        {
            ["category"] = OllamaChat.Choice([.. Categories.Keys.Where(k => k != "NONE"), "NONE"]),
            ["organised"] = new JsonObject { ["type"] = "boolean" },
            ["parties"] = new JsonObject { ["type"] = "array", ["maxItems"] = PageJudgments.MaxParties, ["items"] = PartySchema() },
        },
    };

    private static JsonObject PartySchema() => new()
    {
        ["type"] = "object",
        ["required"] = new JsonArray("name", "kind"),
        ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" }, ["kind"] = OllamaChat.Choice(Kinds.Keys) },
    };

    internal static PageJudgeAnswer? Parse(string reply)
    {
        var content = OllamaChat.ReadMessageContent(reply);
        using var inner = Json(content);
        if (inner is null) return null;
        var root = inner.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("category", out var c) || c.ValueKind != JsonValueKind.String || !Categories.TryGetValue(c.GetString()!, out var category)
            || !root.TryGetProperty("organised", out var o) || o.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !root.TryGetProperty("parties", out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        var parties = list.EnumerateArray().Select(Party).ToList();
        return parties.Contains(null) ? null : new(category, o.GetBoolean(), parties.ConvertAll(p => p!));
    }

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

    private static PageParty? Party(JsonElement p) =>
        p.ValueKind != JsonValueKind.Object
        || !p.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String
        || !p.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || !Kinds.TryGetValue(k.GetString()!, out var kind)
            ? null : new(name.GetString()!, kind);

    private static Dictionary<string, T> Names<T>() where T : struct, Enum =>
        Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()), StringComparer.Ordinal);
}
