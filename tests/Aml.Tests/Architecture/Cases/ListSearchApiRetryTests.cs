using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aml.Services.Cases.Intake;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// The list search through the API (identity-adjudication.md#retrieval-modes) on a list that changes on every read:
/// each search endpoint answers 503 LIST_CHANGING with Retry-After and logs no failure. Invented data.
/// </summary>
[Architecture(typeof(CaseListSearch))]
public sealed class ListSearchApiRetryTests(ApiHost api) : IClassFixture<ApiHost>
{
    private static MultipartFormDataContent Form(IReadOnlyDictionary<string, string> files, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, content) in files) form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "files", name);
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        return form;
    }

    private static async Task<string> CaseIdAsync(HttpResponseMessage created, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString()!;
    }

    [Fact]
    public async Task A_list_that_changes_on_every_read_answers_503_list_changing_with_retry_after_on_every_search_endpoint_and_logs_no_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new ErrorLogs();
        // The server runs each request in this test's flow, so FlowMeasurements hears this test's answers only.
        await using var changing = api.WithWebHostBuilder(b => b
            .ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<Services.Ports.IListStore>(sp =>
                new AlwaysChangingStore(ActivatorUtilities.CreateInstance<Infra.PartiesAndLists.Persistence.ListStore>(sp)))
                .Configure<Microsoft.AspNetCore.TestHost.TestServerOptions>(o => o.PreserveExecutionContext = true)));
        using var http = changing.CreateClient();
        using var platformUnavailable = new FlowMeasurements("aml.platform.unavailable");
        using var analyses = new FlowMeasurements("aml.analyses");
        var files = Case("林志豪");
        using var created = await http.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-changing", triggerEventId = "e-plain", files }, ct);
        var caseId = await CaseIdAsync(created, ct);

        async Task Unavailable(HttpResponseMessage r)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            Assert.Equal(["1"], r.Headers.GetValues("Retry-After"));
            Assert.Equal("/api/v1/codes/LIST_CHANGING", (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("type").GetString());
        }

        using (var r = await http.PostAsJsonAsync("/api/v1/profiles/search", new { name = "林志豪" }, ct)) await Unavailable(r);
        using (var r = await http.PostAsync("/api/v1/cases", Form(files, ("subjectRef", "s-changing"), ("triggerEventId", "e-form"), ("searchList", "true")), ct)) await Unavailable(r);
        using (var r = await http.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-changing", triggerEventId = "e-json", files, searchList = true }, ct)) await Unavailable(r);
        using (var r = await http.PostAsync($"/api/v1/cases/{caseId}/analyses", Form(files, ("searchList", "true")), ct)) await Unavailable(r);
        using (var r = await http.PostAsJsonAsync("/api/v1/batches", new[] { new { subjectRef = "s-changing", triggerEventId = "e-batch", files, searchList = true } }, ct))
            await Unavailable(r);
        Assert.Empty(logs.Errors);
        // A 503 LIST_CHANGING is not the platform's: not counted as PLATFORM_UNAVAILABLE. The one analysis stored above is
        // heard, so this test's requests do reach the listener.
        Assert.Empty(platformUnavailable.Seen);
        Assert.Single(analyses.Seen);
    }

    /// <summary>The real list store whose version moves on every read, as during a long import.</summary>
    private sealed class AlwaysChangingStore(Services.Ports.IListStore inner) : Services.Ports.IListStore
    {
        private long _version;

        public Task<(Services.Ports.ListProfileRecord Current, bool Changed)> CaptureAsync(ProfileId profileId, string contentHash, string sourceText,
            DateTimeOffset now, CancellationToken ct) => inner.CaptureAsync(profileId, contentHash, sourceText, now, ct);

        public Task<IReadOnlyList<Services.Ports.ListProfileRecord>> LatestAsync(CancellationToken ct) => inner.LatestAsync(ct);

        public Task<IReadOnlyList<Services.Ports.ListProfileRecord>> HistoryAsync(ProfileId profileId, CancellationToken ct) => inner.HistoryAsync(profileId, ct);

        public Task<IReadOnlyList<Services.Ports.ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct) =>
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
