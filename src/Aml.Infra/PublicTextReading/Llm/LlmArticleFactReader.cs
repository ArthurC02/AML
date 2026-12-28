using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Digest;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.Llm;

public sealed class LlmArticleFactReader(LlmChat chat, StageLimits limits) : IArticleFactReader
{
    private const int AnswerTokens = 700;

    internal static readonly string Prompt = LlmChat.LoadPrompt("article-facts-prompt.txt");

    private static readonly (string List, ArticleFactKind Kind)[] Lists =
        [("method", ArticleFactKind.DeedMethod), ("place", ArticleFactKind.DeedPlace), ("date", ArticleFactKind.DeedDate)];

    public string Version { get; } = $"{chat.Model}:{LlmChat.HashOf(Prompt)}:{ArticleFacts.Checks}";

    public StageLimits Limits => limits;

    public async Task<IReadOnlyList<ArticleFactClaim>?> ReadAsync(string passages, TimeSpan timeout, CancellationToken ct) =>
        ParseContent(await chat.AskAsync(
            new(LlmChat.Fill(Prompt, ("TEXT", passages)), new("article_facts", Schema()), AnswerTokens, "The language model did not read the article's facts in time"),
            timeout, ct).ConfigureAwait(false));

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray([.. Lists.Select(l => (JsonNode)l.List)]),
        ["properties"] = new JsonObject(Lists.Select(l => KeyValuePair.Create<string, JsonNode?>(l.List,
            new JsonObject { ["type"] = "array", ["maxItems"] = ArticleFacts.MaxOfAKind, ["items"] = new JsonObject { ["type"] = "string" } }))),
    };

    private static List<ArticleFactClaim> ParseContent(string content)
    {
        try
        {
            using var inner = JsonDocument.Parse(content);
            return [.. Lists.SelectMany(l => inner.RootElement.GetProperty(l.List).EnumerateArray(), (l, piece) => new ArticleFactClaim(l.Kind, piece.GetString() ?? throw LlmChat.UnreadableReply()))];
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw LlmChat.UnreadableReply();
        }
    }
}
