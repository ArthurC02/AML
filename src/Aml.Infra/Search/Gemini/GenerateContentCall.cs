using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aml.Core.Search;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Net;

namespace Aml.Infra.Search.Gemini;

internal sealed class GenerateContentCall(HttpClient http, GeminiSettings settings, IGoogleTokens? tokens)
{
    /// <summary>A larger answer is unavailable, not half-read.</summary>
    public const int MaxAnswerBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Outbound = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<JsonDocument> GenerateAsync(string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.GenerateContentUrl)
        {
            Content = new StringContent(Body(query), Encoding.UTF8, "application/json"),
        };
        if (settings.ApiKey is { } key) AddKey(request, key);
        else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(ct).ConfigureAwait(false));
        request.Headers.Accept.ParseAdd("application/json");
        using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is 408 or 429 or >= 500) throw new WebSearchUnavailableException($"Gemini answered {status}.");
        if (status == 400) throw await GeminiFailures.BadRequestAsync(reply, ct).ConfigureAwait(false);
        // Every other refusal (401, 403, 404, another 4xx, a 3xx) is about this host's key, model or project.
        if (!reply.IsSuccessStatusCode) throw new WebSearchProviderFaultException($"Gemini refused this host's request with {status}.");
        return Parsed(await AnswerAsync(reply, ct).ConfigureAwait(false));
    }

    private string Body(string query)
    {
        var parts = new[] { new { text = query } };
        return settings.OnVertex
            ? JsonSerializer.Serialize(new { contents = new[] { new { role = "user", parts } }, tools = new[] { new { googleSearch = new { } } } }, Outbound)
            : JsonSerializer.Serialize(new { contents = new[] { new { parts } }, tools = new[] { new { google_search = new { } } } }, Outbound);
    }

    // Checked here too, so a key that reached the client another way never meets a header parser that would quote it.
    private static void AddKey(HttpRequestMessage request, string key)
    {
        if (!GeminiSettings.IsHeaderValue(key) || !request.Headers.TryAddWithoutValidation("x-goog-api-key", key))
            throw new WebSearchProviderFaultException("Search:Gemini:ApiKey is not a valid header value.");
    }

    // A refusal is about this host's identity, as a refused key is; anything else may pass.
    private async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        try
        {
            return await tokens!.AccessAsync(ct).ConfigureAwait(false);
        }
        catch (GoogleApiException e) when ((int?)e.Status is >= 300 and < 500 and not (408 or 429))
        {
            throw new WebSearchProviderFaultException($"Google refused this host's identity with {(int)e.Status!}.");
        }
        catch (GoogleApiException)
        {
            throw new WebSearchUnavailableException("No access token for Vertex AI could be obtained.");
        }
    }

    private static async Task<byte[]> AnswerAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        byte[]? bytes;
        try
        {
            bytes = reply.Content.Headers.ContentLength > MaxAnswerBytes ? null : await Replies.ReadAtMost(reply, MaxAnswerBytes, ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new WebSearchUnavailableException("Gemini's answer was cut off.");
        }
        return bytes ?? throw new WebSearchUnavailableException($"Gemini's answer is over {MaxAnswerBytes} bytes.");
    }

    private static JsonDocument Parsed(byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            // The parser's message quotes the answer: neither it nor the exception is passed on.
            throw new WebSearchUnavailableException("Gemini's answer is not JSON.");
        }
    }
}
