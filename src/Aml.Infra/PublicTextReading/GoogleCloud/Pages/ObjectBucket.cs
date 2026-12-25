using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Infra.GoogleCloud;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Pages;

internal sealed record StoredObject(long Generation, byte[] Content);

internal sealed record ListedObject(string Name, long Generation, DateTimeOffset CreatedAt);

/// <summary>One bucket through Cloud Storage's JSON API, strongly consistent for each object and for listings. A generation
/// names one write of an object; 0 is no object.</summary>
internal sealed class ObjectBucket(GoogleApi api, string bucket)
{
    private const string Root = "https://storage.googleapis.com/";

    private string Objects => $"storage/v1/b/{Uri.EscapeDataString(bucket)}/o";

    public async Task<StoredObject?> ReadAsync(string name, CancellationToken ct)
    {
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Root}{Objects}/{Uri.EscapeDataString(name)}?alt=media"), ct, HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        var generation = answer.Headers.TryGetValues("x-goog-generation", out var values) ? values.Single() : throw new InvalidDataException("An object came without its generation.");
        return new StoredObject(Number(generation), await answer.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    /// <summary>The generation written, or null when the object is no longer at <paramref name="over"/> (null: whatever it is
    /// at). A write sent twice is refused by its own first landing, so a refusal reads the object back: the same bytes there
    /// are this write.</summary>
    /// <param name="customTime">What the bucket's lifecycle rule counts from; each write is a whole object, so one without it
    /// has none, whatever the object before it had.</param>
    public async Task<long?> WriteAsync(string name, byte[] content, long? over, CancellationToken ct, DateTimeOffset? customTime = null)
    {
        var condition = over is { } generation ? $"&ifGenerationMatch={generation.ToString(CultureInfo.InvariantCulture)}" : "";
        var metadata = new Dictionary<string, object> { ["name"] = name };
        if (customTime is { } time) metadata["customTime"] = time.UtcDateTime;
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, $"{Root}upload/{Objects}?uploadType=multipart{condition}")
        {
            Content = new MultipartContent("related")
            {
                JsonContent.Create(metadata),
                new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
            },
        }, ct, HttpStatusCode.PreconditionFailed).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.PreconditionFailed)
            return await ReadAsync(name, ct).ConfigureAwait(false) is { } there && there.Content.AsSpan().SequenceEqual(content) ? there.Generation : null;
        using var written = await JsonAsync(answer, ct).ConfigureAwait(false);
        return Number(written.RootElement.GetProperty("generation").GetString());
    }

    /// <summary>False when the object is there at another generation than <paramref name="generation"/> (null: any).</summary>
    public async Task<bool> DeleteAsync(string name, long? generation, CancellationToken ct)
    {
        var condition = generation is { } at ? $"?ifGenerationMatch={at.ToString(CultureInfo.InvariantCulture)}" : "";
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"{Root}{Objects}/{Uri.EscapeDataString(name)}{condition}"), ct,
            HttpStatusCode.NotFound, HttpStatusCode.PreconditionFailed).ConfigureAwait(false);
        return answer.StatusCode != HttpStatusCode.PreconditionFailed;
    }

    /// <summary>In the names' order, those before <paramref name="endName"/> when given; one request for up to 1000 objects.</summary>
    public async Task<IReadOnlyList<ListedObject>> ListAsync(string prefix, string? endName, CancellationToken ct)
    {
        var listed = new List<ListedObject>();
        var query = $"?prefix={Uri.EscapeDataString(prefix)}&fields=items(name,generation,timeCreated),nextPageToken" + (endName is null ? "" : $"&endOffset={Uri.EscapeDataString(endName)}");
        var next = "";
        while (next is not null)
        {
            using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Root}{Objects}{query}{next}"), ct).ConfigureAwait(false);
            using var page = await JsonAsync(answer, ct).ConfigureAwait(false);
            listed.AddRange(Items(page.RootElement));
            next = page.RootElement.TryGetProperty("nextPageToken", out var token) ? $"&pageToken={Uri.EscapeDataString(token.GetString()!)}" : null;
        }
        return listed;
    }

    private static List<ListedObject> Items(JsonElement page) => !page.TryGetProperty("items", out var items) ? []
        : [.. items.EnumerateArray().Select(i => new ListedObject(i.GetProperty("name").GetString()!, Number(i.GetProperty("generation").GetString()), i.GetProperty("timeCreated").GetDateTimeOffset()))];

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage answer, CancellationToken ct) =>
        JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));

    private static long Number(string? text) => long.Parse(text!, NumberStyles.None, CultureInfo.InvariantCulture);
}
