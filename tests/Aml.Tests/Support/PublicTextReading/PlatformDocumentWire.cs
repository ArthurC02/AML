using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests;

internal static class PlatformDocumentWire
{
    internal const string Url = "https://news.example.test/case/7";
    internal static readonly DocumentId Id = DocumentId.Of(Url);
    internal static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    internal static readonly string Pending = Receipt(Url);

    internal static string Receipt(string url) =>
        $$"""{"documentId":"{{DocumentId.Of(url)}}","url":"{{url}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}""";

    internal static DocumentId Numbered(int n) => DocumentId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    internal static string Line(DocumentId documentId, string? document = null) => $$"""{"schemaVersion":2,"documentId":"{{documentId}}","document":{{document ?? "null"}}}""";

    internal static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"end":true,"complete":{{(pending.Length == 0 ? "true" : "false")}},"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    internal static HttpResponseMessage Streamed(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Concat(lines.Select(l => l + "\n")), Encoding.UTF8, GetDocumentsRequest.MediaType) };

    internal static string Receipts(params string[] receipts) =>
        $$"""{"schemaVersion":2,"documents":[{{string.Join(',', receipts.Select(r => $$"""{"receipt":{{r}}}"""))}}]}""";

    internal static string[] Asked(HttpRequestMessage request, string property) =>
        [.. JsonNode.Parse(request.Content!.ReadAsStream())![property]!.AsArray().Select(v => (string)v!)];

    internal static PlatformDocuments Client(HttpMessageHandler platform, TimeProvider? clock = null, Action<string, int?, TimeSpan>? observe = null) =>
        new(new(new HttpClient(platform) { BaseAddress = new Uri("http://platform.test/") }, TimeSpan.FromSeconds(120), clock ?? new ManualTimeProvider(T0)), PlatformStub.KnownCode, observe);

    internal static async Task<DocumentRecord?> GetAsync(this PlatformDocuments client, DocumentId documentId, CancellationToken ct) =>
        Assert.Single(await client.GetAllAsync([documentId], TimeSpan.Zero, ct).ToListAsync(ct)).Record;

    internal static Task<DocumentRecord?> GetAsync(string document) =>
        Client(PlatformStub.Document(Id, document)).GetAsync(Id, TestContext.Current.CancellationToken);

    internal static Task<DocumentRecord?> GetAsync(JsonObject document) => GetAsync(document.ToJsonString());

    internal static async Task RefusedAsync(JsonObject document, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<PlatformUnavailableException>(() => GetAsync(document))).Message, StringComparison.Ordinal);

    internal static JsonObject Written(DocumentRecord document) => JsonNode.Parse(JsonSerializer.Serialize(document, AmlJson.Options))!.AsObject();

    internal static JsonObject NotRead(string status) => JsonNode.Parse($$"""
        {"documentId":"{{Id}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}
        """)!.AsObject();

    internal static JsonObject With(this JsonObject document, string member, string? value)
    {
        var steps = member.Split('/');
        var parent = steps[..^1].Aggregate((JsonNode)document, (node, step) => int.TryParse(step, out var i) ? node[i]! : node[step]!).AsObject();
        parent.Remove(steps[^1]);
        if (value is not null) parent[steps[^1]] = JsonNode.Parse(value);
        return document;
    }
}
