using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Ports;

namespace Aml.Tests;

/// <summary>
/// Cloud Storage, Cloud Tasks and the fact store from memory, at the HTTP boundary: an object has a generation, given anew by each write and
/// checked by ifGenerationMatch (412; 0 only for no object), its creation time by the test's clock; a task's name stays taken
/// (409) for a day; a table's rows are those of the inserts taken. A test can stop the process before a write, lose a write's answer, or let another writer in first.
/// </summary>
public sealed class CloudStandIn(TimeProvider clock) : HttpMessageHandler, IGoogleTokens
{
    private const string FactJobs = "https://bigquery.googleapis.com/bigquery/v2/projects/project-1/jobs";
    private const string FactTables = "https://bigquery.googleapis.com/bigquery/v2/projects/project-1/datasets/facts/tables/";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _factJobs = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, (long Generation, byte[] Content, DateTimeOffset CreatedAt, string? CustomTime)> _objects = new(StringComparer.Ordinal);
    private long _generation = 1000;

    /// <summary>Every request that landed: "write pending/…", "delete …", "read …", "list …", "task …".</summary>
    public List<string> Landed { get; } = [];

    /// <summary>The tasks made, by name, each with its request as sent; a test runs one by its body.</summary>
    public Dictionary<string, JsonElement> Tasks { get; } = new(StringComparer.Ordinal);

    /// <summary>The parameters of each write of facts, by table.</summary>
    public List<Dictionary<string, string>> Facts { get; } = [];

    /// <summary>How many more changes land before the process stops; null: it does not.</summary>
    public int? ChangesLeft { get; set; }

    /// <summary>The next change whose text contains this lands, and its answer is lost once.</summary>
    public string? LoseAnswerOf { get; set; }

    /// <summary>Run once before the first change whose text contains the key.</summary>
    public (string Change, Func<Task> Other)? First { get; set; }

    /// <summary>Run before every change, but for those it makes itself.</summary>
    public Func<Task>? BeforeChange { get; set; }

    private readonly Dictionary<string, DateTimeOffset> _madeAt = new(StringComparer.Ordinal);

    public DateTimeOffset MadeAt(string task) => _madeAt[task];

    public static PageTaskOrder OrderOf(JsonElement task) =>
        JsonSerializer.Deserialize<PageTaskOrder>(task.GetProperty("httpRequest").GetProperty("body").GetBytesFromBase64(), AmlJson.Options)!;

    /// <summary>The bucket's own rule (deploy/cloud/facts.tf): a page's object two days past its custom time is deleted.</summary>
    public void RunLifecycle()
    {
        foreach (var name in _objects.Where(o => o.Key.StartsWith("pages/", StringComparison.Ordinal) && o.Value.CustomTime is { } time
            && clock.GetUtcNow() - DateTimeOffset.Parse(time, CultureInfo.InvariantCulture) >= TimeSpan.FromDays(2)).Select(o => o.Key).ToList())
            _objects.Remove(name);
    }

    /// <summary>An object written by neither the store nor a test's page.</summary>
    public void Put(string name) => Write(name, [], customTime: null).Dispose();

    public IReadOnlyList<string> Names => [.. _objects.Keys];

    /// <summary>What the bucket's lifecycle rule counts from; null: the rule never deletes the object.</summary>
    public string? CustomTimeOf(string name) => _objects[name].CustomTime;

    /// <summary>The objects as a reader would tell them apart, without what differs between two equal runs (generations).</summary>
    public string[] State() => [.. _objects.Select(o => o.Key.StartsWith("pages/", StringComparison.Ordinal) ? $"{o.Key} {o.Value.CustomTime} {WithoutMarker(o.Value.Content)}" : o.Key)];

    private static string WithoutMarker(byte[] content) =>
        string.Join(',', JsonDocument.Parse(content).RootElement.EnumerateObject().Where(p => p.Name != "marker").Select(p => p.ToString()));

    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");

    public Task<string> IdentityAsync(string audience, CancellationToken ct) => Task.FromResult("identity-for-" + audience);

    public GoogleApi Api() => new(new HttpClient(this, disposeHandler: false), this, clock);

    public static PageQueueSettings Queue { get; } = new("project-1", "asia-east1", "pages", "judgments", new Uri("https://acquisition.example.test/"), "tasks@project-1.iam.gserviceaccount.com");

    /// <summary>The store of the service that receives URLs.</summary>
    public CloudPageStore Store() => new(Api(), new CloudPageSettings("bucket-1", Queue), clock);

    /// <summary>The store of the service that does the tasks' work, which has no queue.</summary>
    public CloudPageStore WorkStore() => new(Api(), new CloudPageSettings("bucket-1", MaxAttempts: 3), clock);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        string? customTime = null;
        var what = What(request);
        if (what == "write") (what, customTime, body) = Uploaded(request.Content!.Headers.ContentType!, body);
        if (First is { } first && what.Contains(first.Change, StringComparison.Ordinal))
        {
            First = null;
            await first.Other();
        }
        var changes = !what.StartsWith("read", StringComparison.Ordinal) && !what.StartsWith("list", StringComparison.Ordinal);
        if (changes && BeforeChange is { } before)
        {
            BeforeChange = null;
            await before();
            BeforeChange = before;
        }
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (changes && ChangesLeft is { } left)
                ChangesLeft = left > 0 ? left - 1 : throw new InvalidOperationException("stopped");
            Landed.Add(what);
            var answer = Answer(what, Query(request), body, customTime);
            if (LoseAnswerOf is not { } lost || !what.Contains(lost, StringComparison.Ordinal)) return answer;
            LoseAnswerOf = null;
            answer.Dispose();
            throw new HttpRequestException("the answer was lost");
        }
        finally
        {
            _gate.Release();
        }
    }

    // multipart/related of two parts: the object's metadata, then its content.
    private static (string What, string? CustomTime, byte[] Content) Uploaded(System.Net.Http.Headers.MediaTypeHeaderValue type, byte[] body)
    {
        Assert.Equal("multipart/related", type.MediaType);
        var boundary = "--" + type.Parameters.Single(p => p.Name == "boundary").Value!.Trim('"');
        var parts = Encoding.UTF8.GetString(body).Split(boundary);
        Assert.Equal(("", 4, "--\r\n"), (parts[0], parts.Length, parts[3]));
        static string Content(string part) => part[(part.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..^2];
        var metadata = JsonDocument.Parse(Content(parts[1])).RootElement;
        return ("write " + metadata.GetProperty("name").GetString(), metadata.TryGetProperty("customTime", out var time) ? time.GetString() : null, Encoding.UTF8.GetBytes(Content(parts[2])));
    }

    private static Dictionary<string, string> Query(HttpRequestMessage request) => request.RequestUri!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);

    private static string What(HttpRequestMessage request)
    {
        var (path, query) = (request.RequestUri!.GetLeftPart(UriPartial.Path), Query(request));
        const string Objects = "https://storage.googleapis.com/storage/v1/b/bucket-1/o";
        return (request.Method.Method, path) switch
        {
            ("POST", "https://storage.googleapis.com/upload/storage/v1/b/bucket-1/o") when query["uploadType"] == "multipart" => "write",
            ("GET", Objects) => "list " + query["prefix"],
            ("GET", _) when path.StartsWith(Objects + "/", StringComparison.Ordinal) && query["alt"] == "media" => "read " + Name(path),
            ("DELETE", _) when path.StartsWith(Objects + "/", StringComparison.Ordinal) => "delete " + Name(path),
            ("POST", "https://cloudtasks.googleapis.com/v2/projects/project-1/locations/asia-east1/queues/pages/tasks"
                or "https://cloudtasks.googleapis.com/v2/projects/project-1/locations/asia-east1/queues/judgments/tasks") => "task",
            ("POST", FactJobs) => "facts",
            ("GET", _) when path.StartsWith(FactJobs + "/", StringComparison.Ordinal) => "read-job " + path[(FactJobs.Length + 1)..],
            ("GET", _) when path.StartsWith(FactTables, StringComparison.Ordinal) && path.EndsWith("/data", StringComparison.Ordinal) => "read-table " + path[FactTables.Length..^"/data".Length],
            _ => throw new NotSupportedException("No such operation."),
        };
        static string Name(string path) => path[(Objects.Length + 1)..] is var name && !name.Contains('/', StringComparison.Ordinal)
            ? Uri.UnescapeDataString(name) : throw new NotSupportedException("An object's name is one path segment.");
    }

    private HttpResponseMessage Answer(string what, Dictionary<string, string> query, byte[] body, string? customTime)
    {
        var (operation, name) = what.Split(' ', 2) is [var o, var n] ? (o, n) : (what, "");
        return operation switch
        {
            "read" => Read(name),
            "write" => Refused(name, query) ? new(HttpStatusCode.PreconditionFailed) : Write(name, body, customTime),
            "delete" => !_objects.ContainsKey(name) ? new(HttpStatusCode.NotFound) : Refused(name, query) ? new(HttpStatusCode.PreconditionFailed) : Delete(name),
            "list" => List(name, query),
            "facts" => Insert(Encoding.UTF8.GetString(body)),
            "read-job" => _factJobs.Contains(name) ? new(HttpStatusCode.OK) { Content = new StringContent(FactStoreStub.Done) } : new(HttpStatusCode.NotFound),
            "read-table" => Table(name),
            _ => Create(JsonDocument.Parse(body).RootElement.GetProperty("task")),
        };
    }

    private bool Refused(string name, Dictionary<string, string> query) =>
        query.TryGetValue("ifGenerationMatch", out var match) && match != Text(_objects.TryGetValue(name, out var there) ? there.Generation : 0);

    private static string Text(long generation) => generation.ToString(CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private HttpResponseMessage Read(string name)
    {
        if (!_objects.TryGetValue(name, out var there)) return new(HttpStatusCode.NotFound);
        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(there.Content) };
        answer.Headers.Add("x-goog-generation", Text(there.Generation));
        return answer;
    }

    private HttpResponseMessage Write(string name, byte[] body, string? customTime)
    {
        _objects[name] = (++_generation, body, clock.GetUtcNow(), customTime);
        return Json(new { name, generation = Text(_generation) });
    }

    private HttpResponseMessage Delete(string name)
    {
        _objects.Remove(name);
        return new(HttpStatusCode.NoContent);
    }

    /// <summary>Two objects a page, so a caller that reads one page of a listing misses the rest.</summary>
    private HttpResponseMessage List(string prefix, Dictionary<string, string> query)
    {
        var after = query.GetValueOrDefault("pageToken", "");
        var found = _objects.Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal) && string.CompareOrdinal(o.Key, after) > 0
            && (!query.TryGetValue("endOffset", out var end) || string.CompareOrdinal(o.Key, end) < 0)).ToList();
        var items = found.Take(2).Select(o => new { name = o.Key, generation = Text(o.Value.Generation), timeCreated = o.Value.CreatedAt });
        return found.Count == 0 ? Json(new { }) : found.Count <= 2 ? Json(new { items }) : Json(new { items, nextPageToken = found[1].Key });
    }

    private HttpResponseMessage Insert(string body)
    {
        var id = JsonDocument.Parse(body).RootElement.GetProperty("jobReference").GetProperty("jobId").GetString()!;
        if (!_factJobs.Add(id)) return new(HttpStatusCode.Conflict);
        var facts = FactStoreStub.Parameters(body);
        var sql = FactStoreStub.Query(body).GetProperty("query").GetString()!;
        if (facts.ContainsKey("reason")) Remove(facts, sql);
        else if (Instant(sql, "`removed_at` >=") is not { } readAt) Facts.Add(facts);
        else if (string.CompareOrdinal(RemovedAt(facts["document_key"]), readAt) < 0)
        {
            Forget(facts["document_key"], f => f.ContainsKey("tombstone"));
            Facts.Add(facts);
        }
        return new(HttpStatusCode.OK);
    }

    // The instants a write's own conditions compare, taken from its SQL: without the condition the write lands.
    private static string? Instant(string sql, string condition) => sql.Split($"{condition} TIMESTAMP '") is [_, var rest, ..] ? rest.Split('\'')[0] : null;

    private string? RemovedAt(string document) => Facts.SingleOrDefault(f => f["document_key"] == document && f.ContainsKey("tombstone"))?["removed_at"];

    private void Remove(Dictionary<string, string> removal, string sql)
    {
        var (document, at) = (removal["document_key"], Instant(sql, "SELECT @document_key,")!);
        var read = Facts.Where(f => f["document_key"] == document && f.ContainsKey("document")).Select(f => JsonDocument.Parse(f["document"]).RootElement[0].GetProperty("fetched_at").GetString());
        if (Instant(sql, "`fetched_at` >") is { } since && read.Any(r => string.CompareOrdinal(r, since) > 0)) return;
        var earlier = RemovedAt(document);
        (removal["tombstone"], removal["removed_at"]) = ($$"""[{"document_key":"{{document}}"}]""", string.CompareOrdinal(earlier, at) > 0 ? earlier! : at);
        Forget(document, _ => true);
        Facts.Add(removal);
    }

    private int Forget(string document, Predicate<Dictionary<string, string>> which) => Facts.RemoveAll(f => f["document_key"] == document && which(f));

    // Every column, whichever were asked for, in one answer.
    private HttpResponseMessage Table(string name)
    {
        var rows = Facts.Where(f => f.ContainsKey(name)).SelectMany(f => JsonDocument.Parse(f[name]).RootElement.EnumerateArray()).Select(r => TableStub.Cells(r.GetRawText())).ToList();
        return new(HttpStatusCode.OK) { Content = new StringContent($$"""{"totalRows":"{{rows.Count}}","rows":[{{string.Join(',', rows)}}]}""") };
    }

    private HttpResponseMessage Create(JsonElement task)
    {
        var name = task.GetProperty("name").GetString()!;
        if (Tasks.ContainsKey(name) && clock.GetUtcNow() - _madeAt[name] < TimeSpan.FromDays(1)) return new(HttpStatusCode.Conflict);
        (Tasks[name], _madeAt[name]) = (task, clock.GetUtcNow());
        return Json(new { name });
    }
}
