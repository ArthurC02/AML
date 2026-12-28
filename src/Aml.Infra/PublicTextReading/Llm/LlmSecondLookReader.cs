using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Infra.PublicTextReading.Llm;

public sealed class LlmSecondLookReader(LlmChat chat)
{
    internal static readonly string FactPrompt = LlmChat.LoadPrompt("second-look-prompt.txt");
    internal static readonly string VerifyPrompt = LlmChat.LoadPrompt("second-look-verify-prompt.txt");
    private static readonly string[] Answers = ["yes", "no", "not_stated"], Subjects = ["yes", "other_person", "no"], Statuses = ["happened", "not_happened"];

    public string Version { get; } = $"{chat.Model}:{LlmChat.HashOf(FactPrompt + VerifyPrompt)}";

    public async Task<SecondLookReply?> ReadAsync(SecondLookQuestion question, TimeSpan timeout, CancellationToken ct) =>
        ParseContent(await chat.AskAsync(
            new(FormatPrompt(question), ChatSchema(question.Verify), LlmChat.StandardAnswerTokens, "The language model did not answer the second look in time"),
            timeout, ct).ConfigureAwait(false), question.Verify);

    internal JsonObject Body(SecondLookQuestion question) =>
        chat.Body(FormatPrompt(question), ChatSchema(question.Verify), LlmChat.StandardAnswerTokens);

    private static ChatSchema ChatSchema(bool verify) =>
        new(verify ? "second_look_verification" : "second_look_fact", Schema(verify));

    private static string FormatPrompt(SecondLookQuestion question) =>
        LlmChat.Fill(question.Verify ? VerifyPrompt : FactPrompt,
            ("PERSON", question.Person), ("QUESTION", question.Question), ("PASSAGE", question.Passage));

    private static JsonObject Schema(bool verify)
    {
        JsonObject properties = verify
            ? new() { ["subject"] = LlmChat.Choice(Subjects), ["status"] = LlmChat.Choice(Statuses) }
            : new() { ["answer"] = LlmChat.Choice(Answers) };
        properties["quote"] = new JsonObject { ["type"] = "string" };
        return new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
            ["properties"] = properties,
        };
    }

    private static SecondLookReply? ParseContent(string content, bool verify)
    {
        try
        {
            using var inner = JsonDocument.Parse(content);
            return Reply(inner.RootElement, verify);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static SecondLookReply? Reply(JsonElement root, bool verify)
    {
        if (!TryString(root, "quote", out var quote)) return null;
        if (!verify)
            return TryString(root, "answer", out var answer) && Answers.Contains(answer)
                ? new SecondLookReply.Fact(answer, quote) : null;
        return TryString(root, "subject", out var subject) && Subjects.Contains(subject)
            && TryString(root, "status", out var status) && Statuses.Contains(status)
            ? new SecondLookReply.Verification(subject, status, quote) : null;
    }

    private static bool TryString(JsonElement obj, string name, [NotNullWhen(true)] out string? value)
    {
        value = obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;
        return value is not null;
    }
}
