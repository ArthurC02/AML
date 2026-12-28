using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PublicTextReading.Llm;

internal sealed record ChatSchema(string Name, JsonObject Schema);

internal sealed record ChatAsk(string Prompt, ChatSchema Response, int MaxTokens, string TimeoutMessage);

public sealed partial class LlmChat(HttpClient http, string model, string? reasoningEffort = null)
{
    internal const int StandardAnswerTokens = 4096;
    private const int TruncationCheckChars = 4000;
    private static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(1);

    internal string Model => model;

    public SemaphoreSlim Turns { get; init; } = new(8);

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    internal async Task<string> AskAsync(ChatAsk ask, TimeSpan timeout, CancellationToken ct) =>
        ReadMessageContent(
            await PostAsync(Body(ask.Prompt, ask.Response, ask.MaxTokens), timeout, ask.TimeoutMessage, ct).ConfigureAwait(false),
            MinPromptTokens(ask.Prompt));

    internal async Task<string> PostAsync(JsonObject body, TimeSpan timeout, string timeoutMessage, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            return await InTurnAsync(body.ToJsonString(), Clock.GetUtcNow() + timeout, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private async Task<string> InTurnAsync(string body, DateTimeOffset due, CancellationToken ct)
    {
        await Turns.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var response = await AnsweredAsync(body, due, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Turns.Release();
        }
    }

    private async Task<HttpResponseMessage> AnsweredAsync(string body, DateTimeOffset due, CancellationToken ct)
    {
        var response = await SendAsync(body, ct).ConfigureAwait(false);
        for (var pause = FirstPause; PauseOf(response, pause) is { } wait && Clock.GetUtcNow() + wait < due; pause *= 2)
        {
            response.Dispose();
            await Task.Delay(wait, Clock, ct).ConfigureAwait(false);
            response = await SendAsync(body, ct).ConfigureAwait(false);
        }
        return response;
    }

    private static TimeSpan? PauseOf(HttpResponseMessage response, TimeSpan pause)
    {
        if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)) return null;
        return response.Headers.RetryAfter?.Delta is { } asked && asked > pause ? asked : pause;
    }

    private async Task<HttpResponseMessage> SendAsync(string body, CancellationToken ct)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        return await http.PostAsync(Endpoint(), content, ct).ConfigureAwait(false);
    }

    internal static string ReadMessageContent(string reply, int minPromptTokens = 0)
    {
        try
        {
            using var outer = JsonDocument.Parse(reply);
            EnsureNotTruncated(outer.RootElement, minPromptTokens);
            return outer.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? throw UnreadableReply();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw UnreadableReply();
        }
    }

    private static int MinPromptTokens(string prompt)
    {
        if (prompt.Length < TruncationCheckChars) return 0;
        var cjk = prompt.Count(TextCharacters.IsCjkUnified);
        return cjk / 2 + (prompt.Length - cjk) / 5;
    }

    private static void EnsureNotTruncated(JsonElement root, int minPromptTokens)
    {
        if (minPromptTokens <= 0) return;
        if (!root.TryGetProperty("usage", out var usage) || !usage.TryGetProperty("prompt_tokens", out var tokens)
            || !tokens.TryGetInt32(out var count) || count < minPromptTokens)
            throw UnreadableReply();
    }

    internal static InvalidDataException UnreadableReply() => new("The language model's reply cannot be read");

    private Uri Endpoint() => new(http.BaseAddress!.AbsoluteUri.TrimEnd('/') + "/chat/completions");

    internal JsonObject Body(string prompt, ChatSchema response, int maxTokens)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
            ["stream"] = false,
            ["temperature"] = 0,
            ["max_tokens"] = maxTokens,
            ["response_format"] = ResponseFormat(response),
        };
        if (reasoningEffort is { Length: > 0 }) body["reasoning_effort"] = reasoningEffort;
        return body;
    }

    private static JsonObject ResponseFormat(ChatSchema response) => new()
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject { ["name"] = response.Name, ["strict"] = true, ["schema"] = response.Schema },
    };

    internal static JsonObject Choice(IEnumerable<string> choices) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(s => (JsonNode)s)]) };

    internal static string Fill(string prompt, params (string Placeholder, string Value)[] values) =>
        Placeholder().Replace(prompt, m => FenceRun().Replace(values.Single(v => v.Placeholder == m.Groups[1].Value).Value, "$& "));

    [GeneratedRegex(@"\{\{([A-Z]+)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("<<(?=<)|>>(?=>)")]
    private static partial Regex FenceRun();

    internal static string HashOf(string prompt) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prompt)))[..12];

    internal static string LoadPrompt(string file)
    {
        using var stream = typeof(LlmChat).Assembly.GetManifestResourceStream("Llm." + file)
            ?? throw new InvalidOperationException($"Embedded resource Llm.{file} is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
