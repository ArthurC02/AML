using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.Llm;

public sealed class LlmStageReader(LlmChat chat, StageLimits limits) : IStageReader
{
    internal const int LongText = 16000, Head = 10000, Tail = 6000;
    internal const string CutMark = "\n（中間省略）\n";
    private const string PersonId = "1";

    internal static readonly string Prompt = LlmChat.LoadPrompt("stage-prompt.txt");

    private static readonly string[] Stages = ["CONVICTED", "ACQUITTED", "DISMISSED", "INDICTED", "WANTED", "ALLEGED", "UNKNOWN"];

    public string Name => StageReaderNames.LanguageModel;

    public string Version { get; } = $"{chat.Model}:{LlmChat.HashOf(Prompt)}";

    public StageLimits Limits => limits;

    public StageSecondLook? SecondLook { get; init; }

    public async Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct) =>
        ParseContent(await chat.AskAsync(
            new(FormatPrompt(text, names), new("stage_answer", Schema()), LlmChat.StandardAnswerTokens, "The language model did not answer in time"),
            timeout, ct).ConfigureAwait(false));

    private static StageAnswer ParseContent(string content)
    {
        try
        {
            return Answer(content);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw LlmChat.UnreadableReply();
        }
    }

    internal JsonObject Body(string text, IReadOnlyList<string> names) =>
        chat.Body(FormatPrompt(text, names), new("stage_answer", Schema()), LlmChat.StandardAnswerTokens);

    private static string FormatPrompt(string text, IReadOnlyList<string> names)
    {
        if (text.Length > LongText) text = text[..Head] + CutMark + text[^Tail..];
        var persons = PersonId + "：" + string.Join("、", names.Where(n => n.Length > 0).Distinct(StringComparer.Ordinal));
        return LlmChat.Fill(Prompt, ("PERSONS", persons), ("TEXT", text));
    }

    private static JsonObject Schema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("persons"),
        ["properties"] = new JsonObject { ["persons"] = new JsonObject { ["type"] = "array", ["items"] = PersonSchema() } },
    };

    private static JsonObject PersonSchema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("id", "stage", "quote"),
        ["properties"] = new JsonObject
        {
            ["id"] = new JsonObject { ["type"] = "string" },
            ["stage"] = LlmChat.Choice(Stages),
            ["quote"] = new JsonObject { ["type"] = "string" },
        },
    };

    private static StageAnswer Answer(string content)
    {
        using var inner = JsonDocument.Parse(content);
        var personOne = inner.RootElement.GetProperty("persons").EnumerateArray().Where(p => (p.TryGetProperty("id", out var i) ? i.ToString() : "") == PersonId);
        var (person, stage) = personOne.Select(p => (Person: p, Stage: KnownStage(p))).FirstOrDefault(x => x.Stage is not null);
        if (stage is not null) return new(Enum.Parse<LegalStage>(stage, ignoreCase: true), Quote(person));
        return personOne.Any() ? throw new InvalidOperationException("No known stage for person 1") : new(LegalStage.Unknown);
    }

    private static string? KnownStage(JsonElement person) =>
        person.TryGetProperty("stage", out var s) && s.ValueKind == JsonValueKind.String && Stages.Contains(s.GetString()) ? s.GetString() : null;

    private static string? Quote(JsonElement person) =>
        person.TryGetProperty("quote", out var q) && q.ToString() is { Length: > 0 } quote ? quote : null;
}
