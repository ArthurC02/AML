using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>Writes a reading by query jobs, one transaction a job; why, and how a whole reading is told:
/// platform-contract.md#how-a-reading-is-written.</summary>
public sealed class BigQueryFactStore(GoogleApi api, FactStoreSettings settings, TimeProvider clock) : IFactStore
{
    internal static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan JobTimeout = TimeSpan.FromMinutes(10);

    private static readonly int Polls = (int)(JobTimeout / Poll);

    private readonly Uri _jobs = new($"https://bigquery.googleapis.com/bigquery/v2/projects/{settings.Project}/jobs");

    private enum JobState { None, Running, Failed, Done }

    public async Task AppendAsync(PageRecord page, DateTimeOffset readAt, CancellationToken ct)
    {
        if (page.Status == PageStatus.Pending) throw new ArgumentException("A page not yet fetched has no facts.", nameof(page));
        var reading = new FactReading(page, readAt);
        // One after another: the extraction row is in the last part.
        foreach (var rows in FactRows.Parts(FactRows.Of(reading)))
            await WriteAsync(Series(reading, rows), Configuration(reading, rows), ct).ConfigureAwait(false);
    }

    /// <summary>One transaction, so a document is never half gone.</summary>
    public Task RemoveAsync(PageRecord page, DateTimeOffset removedAt, CancellationToken ct)
    {
        var (key, at) = (page.DocumentKey, FactReading.Instant(removedAt));
        var statements = Removed.Select(t => FactStatements.Delete(settings, t.Name, t.Partition)).Append(FactStatements.Bury(settings, at));
        return WriteAsync($"removal-{Digest($"{key}@{at}")}",
            Configuration(FactStatements.UnlessReadSince(settings, at, statements), [Parameter(FactStatements.DocumentKey, key), Parameter(FactStatements.Reason, page.Problem ?? "")]), ct);
    }

    private static readonly FactTable[] Removed = [FactTables.Document, FactTables.Extraction, FactTables.Person, FactTables.Event, FactTables.NameKey];

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // From what is written, not how: two versions of this code writing the same rows share it.
    private static string Series(FactReading reading, IReadOnlyList<FactRow> rows) =>
        $"facts-{Digest(string.Join('\n', rows.Select(r => $"{r.Table.Name} {r.Key}").Prepend(reading.ExtractionId)))}";

    private string Configuration(FactReading reading, IReadOnlyList<FactRow> rows)
    {
        var tables = rows.GroupBy(r => r.Table).ToList();
        var inserts = tables.Select(t => FactStatements.Insert(settings, t.Key, At(t.Key, reading)));
        // Only a judgment is ever withdrawn. Published again it must be found again, but not by a reading made before.
        return Configuration(reading.Page.JudgmentId is null ? inserts : FactStatements.UnlessRemovedSince(settings, reading.ReadAt, inserts.Prepend(FactStatements.Unbury(settings))),
            tables.Select(t => Parameter(t.Key.Name, $"[{string.Join(',', t.Select(r => r.Json))}]")).Prepend(Parameter(FactStatements.DocumentKey, reading.DocumentKey)));
    }

    private static string Configuration(IEnumerable<string> statements, IEnumerable<object> parameters) => JsonSerializer.Serialize(new
    {
        jobTimeoutMs = $"{(long)JobTimeout.TotalMilliseconds}", // an int64 is a string in this API
        query = new { query = FactStatements.Transaction(statements), useLegacySql = false, parameterMode = "NAMED", queryParameters = parameters },
    }, FactRows.Json);

    private static string At(FactTable table, FactReading reading) =>
        table == FactTables.Document ? FactReading.Instant(reading.Page.FetchedAt!.Value) : reading.ReadAt;

    private static object Parameter(string name, string value) => new { name, parameterType = new { type = "STRING" }, parameterValue = new { value } };

    // Jobs …-1, …-2: the next is used only once the one before it has failed, so no two of a series ever run at once.
    private async Task WriteAsync(string series, string configuration, CancellationToken ct)
    {
        var run = 1;
        var state = await StateAsync(series, run, ct).ConfigureAwait(false);
        while (state == JobState.Failed) state = await StateAsync(series, ++run, ct).ConfigureAwait(false);
        if (state == JobState.None) state = await StartAsync(series, run, configuration, ct).ConfigureAwait(false);
        for (var polled = 0; state == JobState.Running; polled++)
            state = await LaterAsync(series, run, polled, ct).ConfigureAwait(false);
        if (state == JobState.None) throw new GoogleApiException(null, "BigQuery does not know the job of a write it took.");
        if (state == JobState.Failed) throw new GoogleApiException(null, "BigQuery ended the write in an error; none of its rows were kept.");
    }

    // A conflict: another delivery, or this request sent again, has started it.
    private async Task<JobState> StartAsync(string series, int run, string configuration, CancellationToken ct)
    {
        var reference = JsonSerializer.Serialize(new { projectId = settings.Project, jobId = $"{series}-{run}", location = settings.Location });
        var body = Encoding.UTF8.GetBytes($$"""{"jobReference":{{reference}},"configuration":{{configuration}}}""");
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, _jobs)
        {
            Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue("application/json", "utf-8") } },
        }, ct, HttpStatusCode.Conflict).ConfigureAwait(false);
        return await StateAsync(series, run, ct).ConfigureAwait(false);
    }

    private async Task<JobState> LaterAsync(string series, int run, int polled, CancellationToken ct)
    {
        if (polled == Polls) throw new GoogleApiException(null, "BigQuery did not end the write in time.");
        await Task.Delay(Poll, clock, ct).ConfigureAwait(false);
        return await StateAsync(series, run, ct).ConfigureAwait(false);
    }

    private async Task<JobState> StateAsync(string series, int run, CancellationToken ct)
    {
        using var answer = await api.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri($"{_jobs}/{series}-{run}?location={settings.Location}")),
            ct, HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.NotFound) return JobState.None;
        using var job = await ReadAsync(answer, ct).ConfigureAwait(false);
        var state = Find(job.RootElement, "status", "state") is { ValueKind: JsonValueKind.String } text ? text.GetString() : throw Unreadable();
        // errors alone may be warnings; only errorResult says the job failed.
        return state != "DONE" ? JobState.Running : Find(job.RootElement, "status", "errorResult") is null ? JobState.Done : JobState.Failed;
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage answer, CancellationToken ct)
    {
        try
        {
            return JsonDocument.Parse(await answer.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException)
        {
            // Not passed on: the parser's message quotes the answer.
            throw Unreadable();
        }
    }

    private static GoogleApiException Unreadable() => new(null, "BigQuery's answer could not be read.");

    private static JsonElement? Find(JsonElement root, params ReadOnlySpan<string> path)
    {
        JsonElement? at = root;
        foreach (var name in path)
            at = at is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var next) && next.ValueKind != JsonValueKind.Null ? next : null;
        return at;
    }
}
