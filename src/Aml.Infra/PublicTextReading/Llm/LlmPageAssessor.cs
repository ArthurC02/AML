using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Platform;
using Aml.Infra.SharedKernel;

namespace Aml.Infra.PublicTextReading.Llm;

public sealed class LlmPageAssessor(LlmChat chat, Action<string>? failed = null) : IPageAssessor
{
    private const int AnswerTokens = 1024;

    internal static readonly string Prompt = LlmChat.LoadPrompt("page-assessment-prompt.txt");

    private static readonly string PromptHash = LlmChat.HashOf(Prompt);

    private static readonly Dictionary<string, PageCategory> Categories = ExactEnums.Names<PageCategory>();
    private static readonly Dictionary<string, PagePartyKind> Kinds = ExactEnums.Names<PagePartyKind>();

    public string Version { get; } = VersionOf(chat.Model);

    public static string VersionOf(string model) => $"{model}:{PromptHash}";

    public async Task<PageAssessorAnswer?> AssessAsync(string text, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var content = await chat.AskAsync(
                new(FormatPrompt(text), new("page_judgment", Schema()), AnswerTokens, "The language model did not assess the page in time"),
                timeout, ct).ConfigureAwait(false);
            return ParseContent(content) ?? throw new InvalidDataException();
        }
        catch (Exception e) when (e is InvalidDataException || (e is TimeoutException or HttpRequestException or IOException && !ct.IsCancellationRequested))
        {
            failed?.Invoke(e.GetType().Name);
            return null;
        }
    }

    private static string FormatPrompt(string text) =>
        LlmChat.Fill(Prompt, ("TEXT", "| " + text.ReplaceLineEndings("\n| ")));

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("category", "organised", "parties"),
        ["properties"] = new JsonObject
        {
            ["category"] = LlmChat.Choice([.. Categories.Keys.Where(k => k != "NONE"), "NONE"]),
            ["organised"] = new JsonObject { ["type"] = "boolean" },
            ["parties"] = new JsonObject { ["type"] = "array", ["maxItems"] = PageAssessments.MaxParties, ["items"] = PartySchema() },
        },
    };

    private static JsonObject PartySchema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("name", "kind"),
        ["properties"] = new JsonObject { ["name"] = new JsonObject { ["type"] = "string" }, ["kind"] = LlmChat.Choice(Kinds.Keys) },
    };

    private static PageAssessorAnswer? ParseContent(string content)
    {
        using var inner = Json(content);
        if (inner is null) return null;
        var root = inner.RootElement;
        if (root.Text("category") is not { } c || !Categories.TryGetValue(c, out var category)
            || !root.TryGetProperty("organised", out var o) || o.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || root.Field("parties", JsonValueKind.Array) is not { } list)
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
        p.Text("name") is { } name && p.Text("kind") is { } k && Kinds.TryGetValue(k, out var kind) ? new(name, kind) : null;
}
