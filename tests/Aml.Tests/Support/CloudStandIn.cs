using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class CloudStandIn(TimeProvider clock) : HttpMessageHandler, IGoogleTokens
{
    private const string Objects = "https://storage.googleapis.com/storage/v1/b/bucket-1/o";
    private const string FactJobs = "https://bigquery.googleapis.com/bigquery/v2/projects/project-1/jobs";
    private const string FactTables = "https://bigquery.googleapis.com/bigquery/v2/projects/project-1/datasets/facts/tables/";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CloudBucket _bucket = new(clock);
    private readonly CloudFacts _facts = new();
    private readonly Dictionary<string, DateTimeOffset> _madeAt = new(StringComparer.Ordinal);

    public List<string> Landed { get; } = [];

    public Dictionary<string, JsonElement> Tasks { get; } = new(StringComparer.Ordinal);

    public List<Dictionary<string, string>> Facts => _facts.Rows;

    public int? ChangesLeft { get; set; }

    public string? LoseAnswerOf { get; set; }

    public (string Change, Func<Task> Other)? First { get; set; }

    public Func<Task>? BeforeChange { get; set; }

    public DateTimeOffset MadeAt(string task) => _madeAt[task];

    public static DocumentTaskOrder OrderOf(JsonElement task) =>
        JsonSerializer.Deserialize<DocumentTaskOrder>(task.GetProperty("httpRequest").GetProperty("body").GetBytesFromBase64(), AmlJson.Options)!;

    public void RunLifecycle() => _bucket.RunLifecycle();

    public void Put(string name) => _bucket.Write(name, [], customTime: null).Dispose();

    public IReadOnlyList<string> Names => _bucket.Names;

    public string? CustomTimeOf(string name) => _bucket.CustomTimeOf(name);

    public string[] State() => _bucket.State();

    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");

    public Task<string> IdentityAsync(string audience, CancellationToken ct) => Task.FromResult("identity-for-" + audience);

    public GoogleApi Api() => new(new HttpClient(this, disposeHandler: false), this, clock);

    public static DocumentQueueSettings Queue { get; } = new("project-1", "asia-east1", "pages", "judgments", new Uri("https://acquisition.example.test/"), "tasks@project-1.iam.gserviceaccount.com");

    public CloudDocumentStore Store() => new(Api(), new CloudDocumentSettings("bucket-1", Queue), clock);

    public CloudDocumentStore WorkStore() => new(Api(), new CloudDocumentSettings("bucket-1", MaxAttempts: 3), clock);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        string? customTime = null;
        var what = What(request);
        if (what == "write") (what, customTime, body) = Uploaded(request.Content!.Headers.ContentType!, body);
        var changes = !what.StartsWith("read", StringComparison.Ordinal) && !what.StartsWith("list", StringComparison.Ordinal);
        await OthersFirstAsync(what, changes);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (changes) CountChange();
            Landed.Add(what);
            return Lost(what, Answer(what, Query(request), (body, customTime)));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task OthersFirstAsync(string what, bool changes)
    {
        if (First is { } first && what.Contains(first.Change, StringComparison.Ordinal))
        {
            First = null;
            await first.Other();
        }
        if (!changes || BeforeChange is not { } before) return;
        BeforeChange = null;
        await before();
        BeforeChange = before;
    }

    private void CountChange()
    {
        if (ChangesLeft is { } left) ChangesLeft = left > 0 ? left - 1 : throw new InvalidOperationException("stopped");
    }

    private HttpResponseMessage Lost(string what, HttpResponseMessage answer)
    {
        if (LoseAnswerOf is not { } lost || !what.Contains(lost, StringComparison.Ordinal)) return answer;
        LoseAnswerOf = null;
        answer.Dispose();
        throw new HttpRequestException("the answer was lost");
    }

    private static (string What, string? CustomTime, byte[] Content) Uploaded(MediaTypeHeaderValue type, byte[] body)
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
    }

    private static string Name(string path) => path[(Objects.Length + 1)..] is var name && !name.Contains('/', StringComparison.Ordinal)
        ? Uri.UnescapeDataString(name) : throw new NotSupportedException("An object's name is one path segment.");

    private HttpResponseMessage Answer(string what, Dictionary<string, string> query, (byte[] Content, string? CustomTime) sent)
    {
        var (operation, name) = what.Split(' ', 2) is [var o, var n] ? (o, n) : (what, "");
        return operation switch
        {
            "read" => _bucket.Read(name),
            "write" => _bucket.Write(name, query, sent),
            "delete" => _bucket.Delete(name, query),
            "list" => _bucket.List(name, query),
            "facts" => _facts.Insert(Encoding.UTF8.GetString(sent.Content)),
            "read-job" => _facts.Job(name),
            "read-table" => _facts.Table(name),
            _ => Create(JsonDocument.Parse(sent.Content).RootElement.GetProperty("task")),
        };
    }

    private HttpResponseMessage Create(JsonElement task)
    {
        var name = task.GetProperty("name").GetString()!;
        if (Tasks.ContainsKey(name) && clock.GetUtcNow() - _madeAt[name] < TimeSpan.FromDays(1)) return new(HttpStatusCode.Conflict);
        (Tasks[name], _madeAt[name]) = (task, clock.GetUtcNow());
        return CloudBucket.Json(new { name });
    }
}
