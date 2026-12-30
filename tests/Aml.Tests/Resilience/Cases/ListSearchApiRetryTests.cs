using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseListSearch))]
public sealed class ListSearchApiRetryTests(ApiHost api) : IClassFixture<ApiHost>
{
    [Fact]
    public async Task A_list_that_changes_on_every_read_answers_503_on_a_search_and_a_Case_that_searches_it_waits_without_a_spent_attempt_or_a_logged_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new ErrorLogs();
        await using var changing = WithAChangingList(logs);
        using var http = changing.CreateClient();
        using (var r = await http.PostAsJsonAsync("/api/v1/profiles/search", new { name = "林志豪" }, ct)) await Unavailable(r, ct);

        var created = await http.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-changing", triggerEventId = "e-json", files = Case("林志豪"), searchList = true }, ct).JsonAsync(HttpStatusCode.Accepted);
        var db = changing.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>();
        var waiting = await Wait.UntilAsync(() => db.AnalysisJobAsync(new(created.At("caseId")!), ct), job => job.ErrorCode is not null, "the analysis to be deferred", ct);

        Assert.Equal((JobStatus.Pending, "LIST_CHANGING", 0), (waiting.Status, waiting.ErrorCode, waiting.AttemptCount));
        Assert.Empty(logs.Errors);
    }

    private WebApplicationFactory<Program> WithAChangingList(ErrorLogs logs) => api.WithWebHostBuilder(b => b
        .ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<Services.Ports.IListStore>(sp =>
            new AlwaysChangingStore(ActivatorUtilities.CreateInstance<Infra.PartiesAndLists.Persistence.ListStore>(sp)))
            .Configure<TestServerOptions>(o => o.PreserveExecutionContext = true)));

    private static async Task Unavailable(HttpResponseMessage r, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal(["1"], r.Headers.GetValues("Retry-After"));
        Assert.Equal("/api/v1/codes/LIST_CHANGING", (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("type").GetString());
    }

    private sealed class AlwaysChangingStore(Services.Ports.IListStore inner) : Services.Ports.IListStore
    {
        private long _version;

        public Task<(Services.Ports.ListProfileRecord Current, bool Changed)> CaptureAsync(Services.Ports.ListProfileContent profile, DateTimeOffset now, CancellationToken ct) =>
            inner.CaptureAsync(profile, now, ct);

        public Task<IReadOnlyList<Services.Ports.ListProfileRecord>> LatestAsync(CancellationToken ct) => inner.LatestAsync(ct);

        public Task<Services.Ports.ListProfileRecord?> GetAsync(ProfileId profileId, int? version, CancellationToken ct) => inner.GetAsync(profileId, version, ct);

        public Task<IReadOnlyList<ListProfileVersion>> VersionsAsync(ProfileId profileId, NumberedPage page, CancellationToken ct) => inner.VersionsAsync(profileId, page, ct);

        public Task<IReadOnlyList<Services.Ports.ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct) =>
            inner.ContentVersionsAsync(profileIds, ct);

        public Task<long> VersionAsync(CancellationToken ct) => Task.FromResult(Interlocked.Increment(ref _version));
    }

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
