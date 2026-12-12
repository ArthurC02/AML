using System.Text;
using System.Text.Json;
using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Web;

namespace Aml.Infra.Search;

internal sealed class GenerateContentCall(HttpClient http, GeminiSettings settings)
{
    /// <summary>A larger answer is unavailable, not half-read.</summary>
    public const int MaxAnswerBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Outbound = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<JsonDocument> GenerateAsync(string query, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { contents = new[] { new { parts = new[] { new { text = query } } } }, tools = new[] { new { google_search = new { } } } }, Outbound);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.BaseUrl, $"v1beta/models/{settings.Model}:generateContent"))
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        // Checked here too, so a key that reached the client another way never meets a header parser that would quote it.
        if (!GeminiSettings.IsHeaderValue(settings.ApiKey) || !request.Headers.TryAddWithoutValidation("x-goog-api-key", settings.ApiKey))
            throw new WebSearchProviderFaultException("Search:Gemini:ApiKey is not a valid header value.");
        request.Headers.Accept.ParseAdd("application/json");
        using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var status = (int)reply.StatusCode;
        if (status is 408 or 429 or >= 500) throw new WebSearchUnavailableException($"Gemini answered {status}.");
        if (status == 400) throw await GeminiFailures.BadRequestAsync(reply, ct).ConfigureAwait(false);
        // Every other refusal (401, 403, 404, another 4xx, a 3xx) is about this host's key, model or project.
        if (!reply.IsSuccessStatusCode) throw new WebSearchProviderFaultException($"Gemini refused this host's request with {status}.");
        return Parsed(await AnswerAsync(reply, ct).ConfigureAwait(false));
    }

    private static async Task<byte[]> AnswerAsync(HttpResponseMessage reply, CancellationToken ct)
    {
        byte[]? bytes;
        try
        {
            bytes = reply.Content.Headers.ContentLength > MaxAnswerBytes ? null : await PoliteFetcher.ReadAtMost(reply, MaxAnswerBytes, ct).ConfigureAwait(false);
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
