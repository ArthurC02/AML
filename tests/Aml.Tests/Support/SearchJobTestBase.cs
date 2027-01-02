using System.Collections.Concurrent;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests;

public sealed class FakeWebSearch(Func<string, IReadOnlyList<WebSearchResult>> answer) : IWebSearch
{
    public ConcurrentQueue<string> Queries { get; } = new();

    public string Provider => "fake";

    public string? Suggestions { get; init; }

    public static FakeWebSearch Finding(params string[] urls) => new(_ => Results(urls));

    public static IReadOnlyList<WebSearchResult> Results(params string[] urls) => [.. urls.Select((u, i) => new WebSearchResult(i + 1, u, "標題"))];

    public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
    {
        Queries.Enqueue(query);
        return Task.FromResult(new WebSearchAnswer(answer(query), Suggestions));
    }
}

public sealed record SearchParts(IWebSearch Provider)
{
    public string[] Allowed { get; init; } = [SearchJobTestBase.Host];
    public ISearchStore? Store { get; init; }
    public ICaseStore? Cases { get; init; }
    public IPublicDocuments? Documents { get; init; }
    public IDocumentStore? SubmitsTo { get; init; }
    public Func<IReadOnlyDictionary<string, string>, CaseInput> ReadCase { get; init; } = TxtCaseReader.ReadFiles;
    public SearchOptions Options { get; init; } = new() { DocumentWait = TimeSpan.Zero };
    public SearchObserver? Observe { get; init; }
}

public sealed class SearchRuns(SearchService searches, CaseSearchJob job)
{
    public static implicit operator CaseSearchJob(SearchRuns runs) => runs.Job;

    public CaseSearchJob Job => job;

    public Task<SearchRun> SubmitAsync(CaseId caseId, CancellationToken ct) => searches.QueueAsync(new(Guid.NewGuid().ToString()), caseId, ct);
}

public abstract class SearchJobTestBase : ServiceTestBase
{
    public const string Host = "news.example.test";
    protected const string Name = "司徒標記";
    protected const string Page = $"https://{Host}/s/1";
    protected const string OtherPage = $"https://{Host}/s/2";

    protected static readonly SourceWait Wait = new(TimeSpan.FromHours(4), TimeSpan.Zero);

    protected readonly ManualTimeProvider _clock;
    protected readonly DocumentStore _documentStore;
    protected readonly SearchStore _searches;
    protected readonly Dictionary<string, string> _texts = new() { [Page] = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴。" };
    protected readonly Dictionary<string, string> _redirects = [];
    protected readonly LocalDocuments _documents;

    protected SearchJobTestBase() : this(new ManualTimeProvider(T0)) { }

    private SearchJobTestBase(ManualTimeProvider clock) : base(clock)
    {
        _clock = clock;
        _documentStore = new DocumentStore(_db);
        _searches = new SearchStore(_db);
        _documents = Documents();
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static Exception Fault(string failure) => failure switch
    {
        "PROVIDER_NOT_ANSWERING" => new WebSearchUnavailableException("Gemini answered 503."),
        "quota spent for half an hour" => new WebSearchQuotaSpentException("Gemini answered 429.", TimeSpan.FromMinutes(30)),
        "quota spent for a day" => new WebSearchQuotaSpentException("Gemini answered 429.", TimeSpan.FromDays(1)),
        "PLATFORM_NOT_ANSWERING" => new PlatformUnavailableException("The platform answered 503."),
        "PROVIDER_FAULT" => new WebSearchProviderFaultException("Gemini refused this host's request with 403."),
        "PROVIDER_REFUSED" => new WebSearchRejectedException("Gemini refused the query with 400."),
        _ => new PlatformRequestRejectedException("The platform refused the request with 400."),
    };

    protected static string FoundFile(string url) => DocumentSnapshots.FoundFileName(DocumentId.Of(url));

    protected static (string Outcome, string? Use) Outcome(SearchResult r) => (EnumCodes.Code(r.Outcome), r.Use is { } u ? EnumCodes.Code(u) : null);

    protected LocalDocuments Documents(IPageAssessor? assessor = null) =>
        new(_documentStore, (url, _) => Task.FromResult(_texts.TryGetValue(url.AbsoluteUri, out var text)
            ? new PageFetch(_redirects.GetValueOrDefault(url.AbsoluteUri, url.AbsoluteUri), "text/html", DocumentRecord.TextHash(text), "標題", text)
            : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)), _clock, pageAssessor: assessor);

    protected SearchRuns Finding(params string[] urls) => Job(new(FakeWebSearch.Finding(urls)));

    protected SearchRuns Job(SearchParts parts)
    {
        var search = new GroundingSearch(parts.Provider, parts.SubmitsTo ?? _documentStore, parts.Allowed, _clock);
        var store = parts.Store ?? _searches;
        var caseFiles = new FakeCaseInputFiles(parts.ReadCase);
        var searches = new SearchService(store, parts.Options, Wait, _clock, search, parts.Observe);
        return new(searches, new(searches, store, new HeldDocuments(parts.Documents ?? _documents, parts.Options, _clock),
            new(parts.Cases ?? _cases, _caseService, caseFiles), caseFiles));
    }

    protected JobDispatcher Worker(CaseSearchJob searches, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock, _documents.Fetcher, searches);

    protected async Task<CaseId> CaseAsync(string subject = "s-search")
    {
        var files = ListSearchFiles.Case(Name);
        return (await _caseService.CreateAsync(subject, new TriggerEventId("e-search"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
    }

    protected Task ReadAsync(string url) => _documents.ReadNowAsync(url, transient: false, Ct);

    protected async Task FetchQueuedAsync(string url)
    {
        var queued = await _documents.StoredAsync(DocumentId.Of(url), Ct);
        Assert.Equal(DocumentStatus.Pending, queued.Record.Status);
        await _documents.FetchAsync(new PageJob(queued.Record.DocumentId, url), queued.JobId, lastAttempt: true, () => Task.CompletedTask, Ct);
    }

    protected async Task<int?> RunAsync(CaseSearchJob searches, SearchRun run, Func<Task>? beforeWrite = null, string owner = SearchAttempts.Owner)
    {
        await _db.RunHeldAsync(searches, run, Ct, beforeWrite, owner);
        return (await StoredAsync(run)).Revision;
    }

    protected async Task<SearchRun> RunUntilSettledAsync(JobDispatcher worker, SearchRun run)
    {
        for (var round = 0; round < 6 && (await StoredAsync(run)).Status is not (SearchRunStatus.Completed or SearchRunStatus.Failed); round++)
            await worker.RunOnceAsync(Ct);
        return await StoredAsync(run);
    }

    protected async Task<SearchRun> StoredAsync(SearchRun run) => (await _searches.GetAsync(run.SearchId, Ct))!;

    protected Task<JobItem> JobOfAsync(SearchRun run) => _db.JobAsync(run.JobId, Ct);

    protected async Task<int> RevisionAsync(CaseId caseId) => (await _cases.GetAsync(caseId, Ct))!.CurrentRevision;

    protected async Task<int> CountAsync(string from)
    {
        await using var c = await _db.OpenAsync(Ct);
        return await c.QuerySingleAsync<int>("SELECT COUNT(*) FROM " + from);
    }
}
