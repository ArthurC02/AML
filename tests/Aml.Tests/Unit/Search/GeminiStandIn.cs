using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;

namespace Aml.Tests.Unit.Search;

internal static class GeminiStandIn
{
    internal const string Key = "KEY-SECRET-4711";
    internal const string Query = "\"王大明\" (詐欺 OR 洗錢)";
    internal const string Redirect = "https://vertexaisearch.cloud.google.com/grounding-api-redirect/";
    internal static readonly GeminiSettings Settings = new(Key, "test-model", new Uri("https://gemini.example.test/"), TimeSpan.FromSeconds(10));

    internal static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    internal static HttpResponseMessage Moved(string location) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    internal static GeminiWebSearch SearchOver(Gemini gemini) => new(new HttpClient(gemini), Settings, WebStub.Dns(), TimeProvider.System);

    internal static string Answer(IEnumerable<(string? Uri, string? Title)> chunks, IEnumerable<(string Text, int[] Chunks)>? supports = null, string finish = "STOP") =>
        new JsonObject
        {
            ["candidates"] = new JsonArray(new JsonObject
            {
                ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = "生成的回答，不使用。" }) },
                ["finishReason"] = finish,
                ["groundingMetadata"] = new JsonObject
                {
                    ["webSearchQueries"] = new JsonArray("王大明 詐欺"),
                    ["searchEntryPoint"] = new JsonObject { ["renderedContent"] = "<div>suggestions</div>" },
                    ["groundingChunks"] = new JsonArray([.. chunks.Select(c => (JsonNode)new JsonObject { ["web"] = Web(c) })]),
                    ["groundingSupports"] = new JsonArray([.. (supports ?? []).Select(s => (JsonNode)new JsonObject
                    {
                        ["segment"] = new JsonObject { ["startIndex"] = 0, ["endIndex"] = s.Text.Length, ["text"] = s.Text },
                        ["groundingChunkIndices"] = new JsonArray([.. s.Chunks.Select(i => (JsonNode)i)]),
                    })]),
                },
            }),
        }.ToJsonString();

    private static JsonObject Web((string? Uri, string? Title) c)
    {
        var web = new JsonObject();
        if (c.Uri is not null) web["uri"] = c.Uri;
        if (c.Title is not null) web["title"] = c.Title;
        return web;
    }

    internal static string Row(WebSearchResult r) => $"{r.Rank}|{r.Url}|{r.Title}|{r.Snippet}|{r.Unresolved}";
}

internal sealed record SentToGemini(string Method, string Url, IReadOnlyList<string> Headers, string Body);

internal sealed class Gemini(Func<HttpResponseMessage> api, Func<Uri, CancellationToken, Task<HttpResponseMessage>>? web = null) : HttpMessageHandler
{
    public System.Collections.Concurrent.ConcurrentQueue<SentToGemini> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .Select(h => $"{h.Key}: {string.Join(",", h.Value)}").ToList();
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new(request.Method.Method, request.RequestUri!.AbsoluteUri, headers, body));
        if (request.RequestUri.Host == "gemini.example.test") return api();
        return web is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : await web(request.RequestUri, cancellationToken);
    }
}
