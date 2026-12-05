using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.E2E;

/// <summary>
/// The list search through the API (identity-adjudication.md#retrieval-modes): searchList on POST /api/cases (multipart and
/// JSON) and on a batch item finds the subject's candidates in the list database; the candidate table is empty. Invented data.
/// The tests share one list database (the class fixture), so each uses its own names, and only one test holds a document.
/// </summary>
public sealed class ListSearchApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private static MultipartFormDataContent Form(IReadOnlyDictionary<string, string> files, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, content) in files) form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "files", name);
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        return form;
    }

    private static async Task ImportAsync(HttpClient http, string id, string text, CancellationToken ct)
    {
        using var r = await http.PostAsync("/api/profiles/import", Form(new Dictionary<string, string> { [FileName(id)] = text }), ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    private static async Task<List<(string Key, string Decision)>> HitsAsync(HttpClient http, string caseId, CancellationToken ct, int revisionNumber = 1)
    {
        var revision = await http.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/{revisionNumber}", ct);
        return [.. revision.GetProperty("result").GetProperty("hits").EnumerateArray()
            .Select(h => (h.GetProperty("profile").GetProperty("profileKey").GetString()!, h.GetProperty("identity").GetProperty("decision").GetString()!))];
    }

    [Fact]
    public async Task A_multipart_case_asking_for_the_search_has_the_profile_holding_its_document_as_a_hit()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = api.CreateClient();
        await ImportAsync(http, "801", Profile("801", ["張文華"], ["Wen-hua|Chang"], NationalId), ct);
        var files = Case("張文華", "CHANG WEN HUA", NationalId);

        using var refused = await http.PostAsync("/api/cases", Form(files, ("subjectRef", "s-form"), ("triggerEventId", "e-form"), ("searchList", "maybe")), ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(("/api/codes/INVALID_REQUEST", "searchList"),
            (problem.GetProperty("type").GetString(), problem.GetProperty("errors")[0].GetProperty("parameter").GetString()));

        using var created = await http.PostAsync("/api/cases", Form(files, ("subjectRef", "s-form"), ("triggerEventId", "e-form"), ("searchList", "true")), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!;
        Assert.Equal([("DJ:801", "MATCH")], await HitsAsync(http, caseId, ct));
        var found = await http.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/candidates?source=search", ct);
        Assert.Equal(("DJ:801", "DOCUMENT", "INDEX_SEARCH"),
            (found[0].GetProperty("profileKey").GetString(), found[0].GetProperty("route").GetString(), found[0].GetProperty("mode").GetString()));
    }

    [Fact]
    public async Task A_json_case_without_the_search_has_no_hits_and_a_batch_item_with_it_has_the_namesake()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = api.CreateClient();
        await ImportAsync(http, "811", Profile("811", ["王建宏"], []), ct);

        using var plain = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-json", triggerEventId = "e-json", files = Case("王建宏") }, ct);
        Assert.Equal(HttpStatusCode.Created, plain.StatusCode);
        Assert.Empty(await HitsAsync(http, (await plain.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!, ct));

        using var posted = await http.PostAsJsonAsync("/api/batches",
            new[] { new { subjectRef = "s-batch", triggerEventId = "e-batch", files = Case("王建宏"), searchList = true } }, ct);
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        var batchId = (await posted.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("batchId").GetString();
        await Wait.UntilAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}", ct),
            b => b.GetProperty("succeeded").GetInt32() == 1, "the batch item to succeed", ct);
        var item = (await http.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}?view=full", ct)).GetProperty("items")[0];
        Assert.Equal(["DJ:811"], (await HitsAsync(http, item.GetProperty("caseId").GetString()!, ct)).Select(h => h.Key));
    }

    private static async Task<string> CaseIdAsync(HttpResponseMessage created, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!;
    }

    [Fact]
    public async Task A_json_case_with_the_search_has_its_namesake_and_a_reanalysis_searches_the_list_again_only_when_asked()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = api.CreateClient();
        await ImportAsync(http, "821", Profile("821", ["陳志明"], []), ct);
        var files = Case("陳志明");

        using var created = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-json-search", triggerEventId = "e-json-search", files, searchList = true }, ct);
        var caseId = await CaseIdAsync(created, ct);
        Assert.Equal(["DJ:821"], (await HitsAsync(http, caseId, ct)).Select(h => h.Key));

        // A namesake enters the list: a re-analysis with searchList finds it, one without has no list search.
        await ImportAsync(http, "822", Profile("822", ["陳志明"], []), ct);
        using (var again = await http.PostAsync($"/api/cases/{caseId}/analyses", Form(files, ("searchList", "true")), ct))
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(["DJ:821", "DJ:822"], (await HitsAsync(http, caseId, ct, 2)).Select(h => h.Key).Order(StringComparer.Ordinal));
        using (var plain = await http.PostAsync($"/api/cases/{caseId}/analyses", Form(files), ct))
            Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Empty(await HitsAsync(http, caseId, ct, 3));
        var third = await http.GetFromJsonAsync<JsonElement>($"/api/cases/{caseId}/revisions/3", ct);
        Assert.False(third.GetProperty("result").TryGetProperty("retrieved", out _));
    }

    [Fact]
    public async Task With_the_search_a_file_for_a_profile_outside_the_table_is_refused_on_every_entry_point()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = api.CreateClient();
        await ImportAsync(http, "831", Profile("831", ["黃美華"], []), ct);
        var files = Case("黃美華");
        var steering = new Dictionary<string, string>(files) { [FileName("831")] = Profile("831", ["黃美華"], [], dob: "1950/1/1") };

        async Task Refused(HttpResponseMessage r)
        {
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            var problem = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
            var error = problem.GetProperty("errors")[0];
            Assert.Equal(("/api/codes/INPUT_UNREADABLE", FileName("831"), "NOT_IN_CASE_TABLE"),
                (problem.GetProperty("type").GetString(), error.GetProperty("file").GetString(), error.GetProperty("problem").GetString()));
        }

        using (var r = await http.PostAsync("/api/cases", Form(steering, ("subjectRef", "s-steer"), ("triggerEventId", "e-form"), ("searchList", "true")), ct)) await Refused(r);
        using (var r = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-steer", triggerEventId = "e-json", files = steering, searchList = true }, ct)) await Refused(r);
        using (var r = await http.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s-steer", triggerEventId = "e-batch", files = steering, searchList = true } }, ct))
            await Refused(r);

        using var created = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-steer", triggerEventId = "e-reanalysis", files }, ct);
        var caseId = await CaseIdAsync(created, ct);
        using (var r = await http.PostAsync($"/api/cases/{caseId}/analyses", Form(steering, ("searchList", "true")), ct)) await Refused(r);
    }

    [Fact]
    public async Task A_batch_item_asking_for_the_search_whose_files_cannot_be_read_is_queued_and_dead_letters_as_invalid_input()
    {
        var ct = TestContext.Current.CancellationToken;
        using var http = api.CreateClient();
        var files = new Dictionary<string, string> { ["案件資訊.txt"] = "x", ["客戶-背景資料.txt"] = "x" };

        using var posted = await http.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s-bad", triggerEventId = "e-bad", files, searchList = true } }, ct);
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        var batchId = (await posted.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("batchId").GetString();
        await Wait.UntilAsync(() => http.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}", ct),
            b => b.GetProperty("deadLetter").GetInt32() == 1, "the batch item to dead-letter", ct);
        var item = (await http.GetFromJsonAsync<JsonElement>($"/api/batches/{batchId}?view=full", ct)).GetProperty("items")[0];
        Assert.Equal("INVALID_INPUT", item.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task A_list_that_changes_on_every_read_answers_503_list_changing_with_retry_after_on_every_search_endpoint_and_logs_no_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new ErrorLogs();
        // The server runs each request in this test's flow, so FlowMeasurements hears this test's answers only.
        await using var changing = api.WithWebHostBuilder(b => b
            .ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<Core.Ports.IListStore>(sp =>
                new AlwaysChangingStore(ActivatorUtilities.CreateInstance<Infra.Persistence.Repositories.ListStore>(sp)))
                .Configure<Microsoft.AspNetCore.TestHost.TestServerOptions>(o => o.PreserveExecutionContext = true)));
        using var http = changing.CreateClient();
        using var platformUnavailable = new FlowMeasurements("aml.platform.unavailable");
        using var analyses = new FlowMeasurements("aml.analyses");
        var files = Case("林志豪");
        using var created = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-changing", triggerEventId = "e-plain", files }, ct);
        var caseId = await CaseIdAsync(created, ct);

        async Task Unavailable(HttpResponseMessage r)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            Assert.Equal(["1"], r.Headers.GetValues("Retry-After"));
            Assert.Equal("/api/codes/LIST_CHANGING", (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("type").GetString());
        }

        using (var r = await http.GetAsync("/api/profiles/search?name=林志豪", ct)) await Unavailable(r);
        using (var r = await http.PostAsync("/api/cases", Form(files, ("subjectRef", "s-changing"), ("triggerEventId", "e-form"), ("searchList", "true")), ct)) await Unavailable(r);
        using (var r = await http.PostAsJsonAsync("/api/cases", new { subjectRef = "s-changing", triggerEventId = "e-json", files, searchList = true }, ct)) await Unavailable(r);
        using (var r = await http.PostAsync($"/api/cases/{caseId}/analyses", Form(files, ("searchList", "true")), ct)) await Unavailable(r);
        using (var r = await http.PostAsJsonAsync("/api/batches", new[] { new { subjectRef = "s-changing", triggerEventId = "e-batch", files, searchList = true } }, ct))
            await Unavailable(r);
        Assert.Empty(logs.Errors);
        // A 503 LIST_CHANGING is not the platform's: not counted as PLATFORM_UNAVAILABLE. The one analysis stored above is
        // heard, so this test's requests do reach the listener.
        Assert.Empty(platformUnavailable.Seen);
        Assert.Single(analyses.Seen);
    }

    /// <summary>The real list store whose version moves on every read, as during a long import.</summary>
    private sealed class AlwaysChangingStore(Core.Ports.IListStore inner) : Core.Ports.IListStore
    {
        private long _version;

        public Task<(Core.Ports.ListProfileRecord Current, bool Changed, IReadOnlyList<string> QueuedJobIds)> CaptureAsync(string profileId, string contentHash, string sourceText,
            DateTimeOffset now, Func<int, IReadOnlyList<Core.Ports.NewJob>> jobsFor, CancellationToken ct) => inner.CaptureAsync(profileId, contentHash, sourceText, now, jobsFor, ct);

        public Task<Core.Ports.ListProfileRecord?> GetAsync(string profileId, CancellationToken ct) => inner.GetAsync(profileId, ct);

        public Task<IReadOnlyList<Core.Ports.ListProfileRecord>> LatestAsync(CancellationToken ct) => inner.LatestAsync(ct);

        public Task<IReadOnlyList<Core.Ports.ListProfileRecord>> HistoryAsync(string profileId, CancellationToken ct) => inner.HistoryAsync(profileId, ct);

        public Task<IReadOnlyList<Core.Ports.ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<string> profileIds, CancellationToken ct) =>
            inner.ContentVersionsAsync(profileIds, ct);

        public Task<long> VersionAsync(CancellationToken ct) => Task.FromResult(Interlocked.Increment(ref _version));
    }

    /// <summary>Every log entry at Error or above, whatever its category.</summary>
    private sealed class ErrorLogs : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Errors.Enqueue(formatter(state, exception));
        }

        public void Dispose() { }
    }
}
