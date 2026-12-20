using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Dapper;

namespace Aml.Tests.Architecture.Cases;

/// <summary>
/// A Case's URLs (pageUrls, external-sources.md#received-url-source-2) on SQLite under retries and races: three hundred
/// URLs in one submit and one read, a retry after a failed completion write, and an input replaced or a revision
/// written while the PIN_CASE_PAGES job waited. Pages served from memory; invented names.
/// </summary>
[Architecture(typeof(CasePagesService))]
public sealed class CasePagesRetryTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);

    public CasePagesRetryTests() => _pageStore = new PageStore(_db);

    private static string Url(int n) => $"https://{Host}/a/{n}";

    private static PageId Id(int n) => PageId.Of(Url(n));

    // A page naming the subject as indicted; a URL not served is refused by robots.txt.
    private void Serve(params int[] pages)
    {
        foreach (var n in pages)
        {
            var text = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴（第 {n} 則）。";
            _web[Url(n)] = new PageFetch(Url(n), "text/html", PageSnapshots.TextHash(text), "標題", text);
        }
    }

    private LocalPages Pages() => new(_pageStore, (url, _) => Task.FromResult(_web.TryGetValue(url.AbsoluteUri, out var fetch) ? fetch
        : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, PageProblems.RobotsDisallowed)), _clock);

    private CasePagesService CasePages(IReceivedPages pages, ICaseStore? cases = null) =>
        new(_jobs, cases ?? _cases, _caseService, pages, new TxtCaseReader(), new CasePagesOptions { PageWait = TimeSpan.Zero }, _clock);

    private JobDispatcher Worker(LocalPages pages, CasePagesService casePages, int maxAttempts = 3, IJobStore? queue = null) =>
        new(queue ?? _jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock,
            new CaseAnalysisJob(_caseService, new TxtCaseReader(), casePages), pages.Fetcher, casePages);

    // What POST /api/cases does with pageUrls: the URLs received, the Case created with what they gave, its job queued.
    private async Task<CaseId> CreateAsync(CasePagesService casePages, IReadOnlyList<string> urls, CancellationToken ct)
    {
        var received = (await casePages.ReceiveAsync([PageUrls.Read(urls)], ct))[0];
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary(f => f.Key, f => f.Value);
        var created = await _caseService.CreateAsync("s-urls", new TriggerEventId("e-urls"), TxtCaseReader.ReadFiles(files), ct, files);
        await casePages.QueueAsync(created.CaseId, files, ct);
        return created.CaseId;
    }

    private async Task<JobItem?> JobAsync(CaseId caseId, CancellationToken ct) => (await _jobs.GetByKeyAsync(CasePagesService.IdempotencyKey(caseId), ct))?.Item;

    private async Task<JobItem> RunUntilDoneAsync(JobDispatcher worker, CaseId caseId, CancellationToken ct)
    {
        for (var round = 0; round < 6 && (await JobAsync(caseId, ct))!.Status is JobStatus.Pending or JobStatus.Running; round++) await worker.RunOnceAsync(ct);
        return (await JobAsync(caseId, ct))!;
    }

    // Every PENDING job of a type due at the time given (a fetch held back, or let go).
    private async Task DueAsync(string jobType, DateTimeOffset at, string? urlPart = null, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET next_attempt_at = @at WHERE job_type = @jobType AND status = 'PENDING' AND (@urlPart IS NULL OR payload LIKE '%' || @urlPart || '%')",
            new { at = SqliteValues.FormatTime(at), jobType, urlPart });
    }

    private async Task<CasePagesJob> PayloadAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return JsonSerializer.Deserialize<CasePagesJob>(await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_PAGES'"), AmlJson.Options)!;
    }

    private static (string? Status, string? Use) Outcome(RequestedPage p) => (p.Status is { } s ? EnumCodes.Code(s) : null, p.Use is { } u ? EnumCodes.Code(u) : null);

    private async Task<AnalysisRecord> RevisionAsync(CaseId caseId, int revision, CancellationToken ct) => (await _cases.GetAnalysisAsync(caseId, revision, ct))!;

    /// <summary>The pages of <paramref name="inner"/>, counting each submit's URLs and each many-page read's ids and wait.</summary>
    private sealed class Counted(IReceivedPages inner) : IReceivedPages
    {
        public List<int> Submits { get; } = [];
        public List<(int Ids, TimeSpan Wait)> Reads { get; } = [];
        public int Gets { get; private set; }

        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
        {
            Submits.Add(canonicalUrls.Count);
            return inner.SubmitAsync(canonicalUrls, transient, ct);
        }

        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct)
        {
            Reads.Add((pageIds.Count, wait));
            return inner.GetAllAsync(pageIds, wait, ct);
        }

        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct)
        {
            Gets++;
            return inner.GetAsync(pageId, ct);
        }

        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);
    }

    // 300 URLs are one submit and one read as they stand; the job's attempt is one read of its 300 ids: never a call a URL.
    [Fact]
    public async Task Three_hundred_urls_are_one_submit_and_one_read_never_a_call_a_url()
    {
        var ct = TestContext.Current.CancellationToken;
        var counted = new Counted(Pages());
        var casePages = CasePages(counted);
        var urls = Enumerable.Range(1, 300).Select(Url).ToList();

        var caseId = await CreateAsync(casePages, urls, ct);

        Assert.Equal([300], counted.Submits);
        Assert.Equal([(300, TimeSpan.Zero)], counted.Reads);
        var job = await PayloadAsync(ct);
        Assert.Equal(urls.Select(PageId.Of), job.PageIds);
        await using (var c = await _db.OpenAsync(ct))
            Assert.DoesNotContain(Host, await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_PAGES'"), StringComparison.Ordinal);

        var pending = await Assert.ThrowsAsync<PagesPendingException>(() => casePages.RunAsync(job, () => Task.CompletedTask, lastAttempt: false, ct));

        Assert.Equal(CasePagesService.PagesPending, pending.Message);
        Assert.Equal([300], counted.Submits);
        Assert.Equal([(300, TimeSpan.Zero), (300, TimeSpan.Zero)], counted.Reads);
        Assert.Equal(0, counted.Gets);
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    // The first completion write fails after revision 2 (pipeline-api-and-batch.md#controls, checkpoint): the retry writes no
    // revision and names revision 2, whether the pages stand as they did or a page the first attempt found unsettled has
    // settled since.
    [Theory]
    [InlineData(false, "READ", "PINNED")]
    [InlineData(true, "PENDING", "PAGE_NOT_SETTLED")]
    public async Task A_retry_after_a_failed_completion_write_names_the_revision_the_first_attempt_wrote(bool settlesBetween, string status, string use)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var pages = Pages();
        var casePages = CasePages(pages);
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        await DueAsync(JobTypes.PinCasePages, T0.AddYears(10), ct: ct);
        if (settlesBetween)
        {
            await DueAsync(JobTypes.FetchPage, T0.AddYears(10), ct: ct);
            _clock.Advance(TimeSpan.FromMinutes(60));
        }
        else await Worker(pages, casePages).RunOnceAsync(ct);
        var failing = Worker(pages, casePages, queue: new ScriptedQueue(_jobs, completeFailures: 1));
        await DueAsync(JobTypes.PinCasePages, _clock.GetUtcNow(), ct: ct);
        Assert.Equal(1, await failing.RunOnceAsync(ct));
        Assert.Equal((JobStatus.Pending, "EXCEPTION:IOException", 2), ((await JobAsync(caseId, ct))!.Status, (await JobAsync(caseId, ct))!.ErrorCode, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        await DueAsync(JobTypes.PinCasePages, T0.AddYears(10), ct: ct);
        await DueAsync(JobTypes.FetchPage, _clock.GetUtcNow(), ct: ct);
        await Worker(pages, casePages).RunOnceAsync(ct);
        Assert.Equal(PageStatus.Read, (await pages.GetAsync(Id(1), ct))!.Status);
        await DueAsync(JobTypes.PinCasePages, _clock.GetUtcNow(), ct: ct);

        var done = await RunUntilDoneAsync(failing, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, (int?)2, 2), (done.Status, done.CaseId, done.AnalysisRevision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal([(status, use)], (await RevisionAsync(caseId, 2, ct)).Result.RequestedPages!.Select(Outcome));
        Assert.Equal(2, (await casePages.JobAsync(caseId, ct))!.Revision);
    }

    // While the job waits, a re-analysis with new files replaces the Case's input: the job then pins its page into that latest
    // input (the rule the search job follows), as revision 3, with 網頁網址.json naming the page.
    [Fact]
    public async Task A_case_whose_input_was_replaced_while_the_job_waited_takes_the_pages_into_its_latest_input()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var pages = Pages();
        var casePages = CasePages(pages);
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        await Assert.ThrowsAsync<PagesPendingException>(async () => await casePages.RunAsync(await PayloadAsync(ct), () => Task.CompletedTask, false, ct));
        var replaced = ListSearchFiles.Case(Name);
        await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(replaced), ct, replaced);
        Assert.Null((await RevisionAsync(caseId, 2, ct)).Result.RequestedPages);

        var done = await RunUntilDoneAsync(Worker(pages, casePages), caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 3), (done.Status, done.AnalysisRevision));
        var third = await RevisionAsync(caseId, 3, ct);
        Assert.Equal([(Id(1), "READ", "PINNED")], third.Result.RequestedPages!.Select(p => (p.PageId, Outcome(p).Status, Outcome(p).Use)));
        Assert.Equal([Id(1)], third.Result.Pages!.Select(p => p.PageId));
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        string[] expected = [.. replaced.Keys, PageSnapshots.FileName(Id(1)), RequestedPages.FileName];
        Assert.Equal(expected.Order(StringComparer.Ordinal), input.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>The Case store, writing once right after the first read of the Case once armed: so the write lands between the
    /// job's read of the Case and its read of the latest input.</summary>
    private sealed class WriteAfterCaseRead(ICaseStore inner) : ICaseStore
    {
        private Func<Task>? _pending;

        public void Arm(Func<Task> writeOnce) => _pending = writeOnce;

        public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct)
        {
            var read = await inner.GetAsync(caseId, ct);
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, TriggerEventId? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(subjectRef, triggerEventId, after, limit, ct);
    }

    // A revision written between the job's two reads takes the number it would write: its write is refused
    // (INPUT_SUPERSEDED, the job runs again) and the next attempt writes on the newer input.
    [Fact]
    public async Task A_revision_written_between_the_jobs_reads_refuses_its_write_and_the_next_attempt_writes_on_the_newer_input()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var pages = Pages();
        var racing = new WriteAfterCaseRead(_cases);
        var casePages = CasePages(pages, racing);
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        await DueAsync(JobTypes.PinCasePages, T0.AddYears(10), ct: ct);
        await Worker(pages, casePages).RunOnceAsync(ct);
        var job = await PayloadAsync(ct);
        racing.Arm(async () => await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(ListSearchFiles.Case(Name)), ct, ListSearchFiles.Case(Name)));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => casePages.RunAsync(job, () => Task.CompletedTask, false, ct));
        Assert.Equal(2, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);

        Assert.Equal((caseId, (int?)3), await casePages.RunAsync(job, () => Task.CompletedTask, false, ct));
        Assert.Equal([Id(1)], (await RevisionAsync(caseId, 3, ct)).Result.Pages!.Select(p => p.PageId));
    }
}
