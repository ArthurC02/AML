using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Infra.Models;

/// <summary>The measured factual and verification questions, on the same Ollama endpoint as the stage reader.</summary>
public sealed partial class OllamaSecondLookReader(HttpClient http, string model)
{
    internal static readonly string FactPrompt = OllamaStageReader.LoadPrompt("second-look-prompt.txt");
    internal static readonly string VerifyPrompt = OllamaStageReader.LoadPrompt("second-look-verify-prompt.txt");
    private static readonly string[] Answers = ["yes", "no", "not_stated"], Subjects = ["yes", "other_person", "no"], Statuses = ["happened", "not_happened"];

    public async Task<SecondLookReply?> ReadAsync(SecondLookQuestion question, TimeSpan timeout, CancellationToken ct) =>
        Parse(await OllamaStageReader.PostChatAsync(http, Body(question), timeout,
            "The language model did not answer the second look in time", ct).ConfigureAwait(false), question.Verify);

    internal JsonObject Body(SecondLookQuestion question)
    {
        var prompt = Placeholder().Replace(question.Verify ? VerifyPrompt : FactPrompt, m => m.Groups[1].Value switch
        {
            "PERSON" => question.Person,
            "QUESTION" => question.Question,
            _ => question.Passage,
        });
        return OllamaStageReader.ChatBody(model, prompt, Schema(question.Verify));
    }

    private static JsonObject Schema(bool verify)
    {
        JsonObject properties = verify
            ? new() { ["subject"] = Choice(Subjects), ["status"] = Choice(Statuses) }
            : new() { ["answer"] = Choice(Answers) };
        properties["quote"] = new JsonObject { ["type"] = "string" };
        return new()
        {
            ["type"] = "object",
            ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]),
            ["properties"] = properties,
        };

        static JsonObject Choice(string[] choices) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(s => (JsonNode)s)]) };
    }

    internal static SecondLookReply? Parse(string body, bool verify)
    {
        var content = OllamaStageReader.ReadMessageContent(body);
        try
        {
            using var inner = JsonDocument.Parse(content);
            var root = inner.RootElement;
            if (!TryString(root, "quote", out var quote)) return null;
            if (!verify)
                return TryString(root, "answer", out var answer) && Answers.Contains(answer)
                    ? new SecondLookReply.Fact(answer, quote) : null;
            return TryString(root, "subject", out var subject) && Subjects.Contains(subject)
                && TryString(root, "status", out var status) && Statuses.Contains(status)
                ? new SecondLookReply.Verification(subject, status, quote) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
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
