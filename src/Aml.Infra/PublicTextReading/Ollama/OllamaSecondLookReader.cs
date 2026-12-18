using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages.SecondLooks;

namespace Aml.Infra.PublicTextReading.Ollama;

/// <summary>The measured factual and verification questions, on the same Ollama endpoint as the stage reader.</summary>
public sealed partial class OllamaSecondLookReader(HttpClient http, string model)
{
    internal static readonly string FactPrompt = OllamaChat.LoadPrompt("second-look-prompt.txt");
    internal static readonly string VerifyPrompt = OllamaChat.LoadPrompt("second-look-verify-prompt.txt");
    private static readonly string[] Answers = ["yes", "no", "not_stated"], Subjects = ["yes", "other_person", "no"], Statuses = ["happened", "not_happened"];

    public async Task<SecondLookReply?> ReadAsync(SecondLookQuestion question, TimeSpan timeout, CancellationToken ct) =>
        Parse(await OllamaChat.PostAsync(http, Body(question), timeout,
            "The language model did not answer the second look in time", ct).ConfigureAwait(false), question.Verify);

    internal JsonObject Body(SecondLookQuestion question)
    {
        var prompt = Placeholder().Replace(question.Verify ? VerifyPrompt : FactPrompt, m => m.Groups[1].Value switch
        {
            "PERSON" => question.Person,
            "QUESTION" => question.Question,
            _ => question.Passage,
        });
        return OllamaChat.Body(model, prompt, Schema(question.Verify));
    }

    private static JsonObject Schema(bool verify)
    {
        JsonObject properties = verify
            ? new() { ["subject"] = OllamaChat.Choice(Subjects), ["status"] = OllamaChat.Choice(Statuses) }
            : new() { ["answer"] = OllamaChat.Choice(Answers) };
        properties["quote"] = new JsonObject { ["type"] = "string" };
        return new()
        {
            ["type"] = "object",
            ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
            ["properties"] = properties,
        };
    }

    internal static SecondLookReply? Parse(string body, bool verify)
    {
        var content = OllamaChat.ReadMessageContent(body);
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

    [GeneratedRegex(@"\{\{(PERSON|QUESTION|PASSAGE)\}\}")]
    private static partial Regex Placeholder();
}
