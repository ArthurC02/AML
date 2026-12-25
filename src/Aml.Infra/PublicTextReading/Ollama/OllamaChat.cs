using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.Ollama;

/// <summary>What every Ollama reader shares: the chat request and its body, the reply's message, the prompts.</summary>
internal static partial class OllamaChat
{
    internal static async Task<string> PostAsync(HttpClient http, JsonObject body, TimeSpan timeout, string timeoutMessage, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var request = Request(body);
            using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false));
            return await reader.ReadToEndAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    internal static HttpRequestMessage Request(JsonObject body) => new(HttpMethod.Post, "api/chat")
    {
        Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
    };

    internal static string ReadMessageContent(string reply)
    {
        try
        {
            using var outer = JsonDocument.Parse(reply);
            return outer.RootElement.GetProperty("message").GetProperty("content").GetString() ?? throw UnreadableReply();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw UnreadableReply();
        }
    }

    // The underlying exception may quote the reply.
    internal static InvalidDataException UnreadableReply() => new("The language model's reply cannot be read");

    internal static JsonObject Body(string model, string prompt, JsonObject schema, int contextTokens = 24576, int answerTokens = 4096) => new()
    {
        ["model"] = model,
        ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt }),
        ["stream"] = false,
        ["format"] = schema,
        ["options"] = new JsonObject { ["temperature"] = 0, ["seed"] = 1, ["num_ctx"] = contextTokens, ["num_predict"] = answerTokens },
        ["think"] = false,
    };

    internal static JsonObject Choice(IEnumerable<string> choices) => new() { ["type"] = "string", ["enum"] = new JsonArray([.. choices.Select(s => (JsonNode)s)]) };

    /// <summary>One pass, so a placeholder written in a value stays text; no value can form a prompt's &lt;&lt;&lt; or &gt;&gt;&gt; fence
    /// (external-sources.md#page-judgment). Broken with a space, which the quote checks drop.</summary>
    internal static string Fill(string prompt, params (string Placeholder, string Value)[] values) =>
        Placeholder().Replace(prompt, m => FenceRun().Replace(values.Single(v => v.Placeholder == m.Groups[1].Value).Value, "$& "));

    [GeneratedRegex(@"\{\{([A-Z]+)\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("<<(?=<)|>>(?=>)")]
    private static partial Regex FenceRun();

    internal static string LoadPrompt(string file)
    {
        using var stream = typeof(OllamaChat).Assembly.GetManifestResourceStream("Ollama." + file)
            ?? throw new InvalidOperationException($"Embedded resource Ollama.{file} is missing");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal); // a checkout with CRLF line ends still sends the measured prompt
    }
}
