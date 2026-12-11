using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Dapper;

namespace Aml.Tests.Integration.Pages;

/// <summary>
/// A Case's URLs (pageUrls, external-sources.md#received-url-source-2) on SQLite: all URLs submitted in one call, the pages
/// already READ pinned in the first revision, the others by the Case's PIN_CASE_PAGES job as one new revision once their own
/// FETCH_PAGE jobs end or its wait is over. Pages served from memory; invented names.
/// </summary>
public sealed class CasePagesTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);

    public CasePagesTests() => _pageStore = new PageStore(_db);

    private static string Url(int n) => $"https://{Host}/a/{n}";

    private static string Id(int n) => PageUrl.PageId(Url(n));

    // Pages 1 and 2 in the order of their ids (b79d… before e622…), as their snapshot files are read.
    private static readonly string[] Both = [Id(2), Id(1)];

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
        new(_jobs, cases ?? _cases, _caseService, pages, TxtCaseReader.ReadFiles, new CasePagesOptions { PageWait = TimeSpan.Zero }, _clock);

    private BatchService Worker(LocalPages pages, CasePagesService casePages, int maxAttempts = 3, IJobStore? queue = null) =>
        new(queue ?? _jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock,
            new CaseAnalysisJob(_caseService, TxtCaseReader.ReadFiles, casePages), pages.Fetcher, casePages);

    // What POST /api/cases does with pageUrls: the URLs received, the Case created with what they gave, its job queued.
    private async Task<string> CreateAsync(CasePagesService casePages, IReadOnlyList<string> urls, CancellationToken ct)
    {
        var received = (await casePages.ReceiveAsync([PageUrls.Read(urls)], ct))[0];
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary(f => f.Key, f => f.Value);
        var created = await _caseService.CreateAsync("s-urls", "e-urls", TxtCaseReader.ReadFiles(files), ct, files);
        await casePages.QueueAsync(created.CaseId, files, ct);
        return created.CaseId;
    }

    // The pages read ahead, as POST /api/pages and their FETCH_PAGE jobs do.
    private async Task ReadAheadAsync(LocalPages pages, CasePagesService casePages, CancellationToken ct, params int[] n)
    {
        await pages.SubmitAsync([.. n.Select(Url)], transient: false, ct);
        await Worker(pages, casePages).RunOnceAsync(ct);
    }

    private async Task<JobItem?> JobAsync(string caseId, CancellationToken ct) => (await _jobs.GetByKeyAsync(CasePagesService.IdempotencyKey(caseId), ct))?.Item;

    private async Task<JobItem> RunUntilDoneAsync(BatchService worker, string caseId, CancellationToken ct)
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
        return JsonSerializer.Deserialize<CasePagesJob>(await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_PAGES'"), CaseJson.Options)!;
    }

    private static (string? Status, string? Use) Outcome(RequestedPage p) => (p.Status is { } s ? EnumCodes.Code(s) : null, p.Use is { } u ? EnumCodes.Code(u) : null);

    private async Task<AnalysisRecord> RevisionAsync(string caseId, int revision, CancellationToken ct) => (await _cases.GetAnalysisAsync(caseId, revision, ct))!;

    [Fact]
    public async Task Urls_whose_pages_are_all_read_are_pinned_in_the_first_revision_and_queue_no_job()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1, 2);
        var pages = Pages();
        var casePages = CasePages(pages);
        await ReadAheadAsync(pages, casePages, ct, 1, 2);

        var caseId = await CreateAsync(casePages, [Url(1), Url(2)], ct);

        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        var first = await RevisionAsync(caseId, 1, ct);
        Assert.Equal([(Id(1), "READ", "PINNED"), (Id(2), "READ", "PINNED")], first.Result.RequestedPages!.Select(p => (p.PageId, Outcome(p).Status, Outcome(p).Use)));
        // The pages screened in the order of their snapshot files' names.
        Assert.Equal(Both, first.Result.Pages!.Select(p => p.PageId));
        Assert.All(first.Result.Pages!, p => Assert.Equal((Name, RetrievalMode.SourcePage, true), (p.Persons[0].Name, p.Persons[0].Mode, p.Persons[0].Candidate)));
        Assert.Null(await JobAsync(caseId, ct));
    }

    // Revision 1 is written at once without the page still being read; the job, holding the Case's id from its start, defers
    // while the page's own FETCH_PAGE runs, then writes revision 2 with it.
    [Fact]
    public async Task A_page_still_being_read_comes_in_a_second_revision_once_its_fetch_ends()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1, 2);
        var pages = Pages();
        var casePages = CasePages(pages);
        await ReadAheadAsync(pages, casePages, ct, 1);

        var caseId = await CreateAsync(casePages, [Url(1), Url(2)], ct);

        var first = await RevisionAsync(caseId, 1, ct);
        Assert.Equal([("READ", "PINNED"), ("PENDING", null)], first.Result.RequestedPages!.Select(Outcome));
        Assert.Equal([Id(1)], first.Result.Pages!.Select(p => p.PageId));
        var queued = (await JobAsync(caseId, ct))!;
        Assert.Equal((JobStatus.Pending, caseId, (int?)null), (queued.Status, queued.CaseId, queued.AnalysisRevision));
        var payload = await PayloadAsync(ct);
        Assert.Equal((caseId, T0), (payload.CaseId, payload.RequestedAt));
        Assert.Equal([Id(2)], payload.PageIds);

        var done = await RunUntilDoneAsync(Worker(pages, casePages), caseId, ct);

        Assert.Equal((JobStatus.Succeeded, caseId, 2, (string?)null), (done.Status, done.CaseId, done.AnalysisRevision, done.ErrorCode));
        var second = await RevisionAsync(caseId, 2, ct);
        Assert.Equal([("READ", "PINNED"), ("READ", "PINNED")], second.Result.RequestedPages!.Select(Outcome));
        Assert.Equal(Both, second.Result.Pages!.Select(p => p.PageId));
        Assert.Equal(Both, second.Lineage!.Pages!.Select(p => p.PageId));
        Assert.Contains(second.Result.Hits, h => h.Profile.ProfileKey == $"WEB:{Id(2)}-1");
    }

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

        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait, CancellationToken ct)
        {
            Reads.Add((pageIds.Count, wait));
            return inner.GetAllAsync(pageIds, wait, ct);
        }

        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct)
        {
            Gets++;
            return inner.GetAsync(pageId, ct);
        }

        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);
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
        Assert.Equal(urls.Select(PageUrl.PageId), job.PageIds);
        await using (var c = await _db.OpenAsync(ct))
            Assert.DoesNotContain(Host, await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_PAGES'"), StringComparison.Ordinal);

        var pending = await Assert.ThrowsAsync<PagesPendingException>(() => casePages.RunAsync(job, () => Task.CompletedTask, lastAttempt: false, ct));

        Assert.Equal(CasePagesService.PagesPending, pending.Message);
        Assert.Equal([300], counted.Submits);
        Assert.Equal([(300, TimeSpan.Zero), (300, TimeSpan.Zero)], counted.Reads);
        Assert.Equal(0, counted.Gets);
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    /// <summary>The pages of <paramref name="inner"/>, the platform refusing every many-page read while <see cref="Refusing"/> is set.</summary>
    private sealed class Refused(IReceivedPages inner) : IReceivedPages
    {
        public bool Refusing { get; set; }

        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
            inner.SubmitAsync(canonicalUrls, transient, ct);

        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait, CancellationToken ct) =>
            Refusing ? throw new Aml.Core.SharedKernel.PlatformRequestRejectedException("HTTP 400") : inner.GetAllAsync(pageIds, wait, ct);

        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);

        public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);
    }

    // The platform refuses the job's read: dead-lettered at its first attempt, not retried, its view naming the batch it is
    // queued under; a rerun of that batch (POST /api/batches/{batchId}/rerun) runs it again and it pins the page as revision 2.
    [Fact]
    public async Task A_dead_lettered_job_names_its_batch_and_a_rerun_of_that_batch_pins_its_pages()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var pages = Pages();
        var refused = new Refused(pages);
        var casePages = CasePages(refused);
        var worker = Worker(pages, casePages);
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        refused.Refusing = true;

        var dead = await RunUntilDoneAsync(worker, caseId, ct);

        string batchId;
        await using (var c = await _db.OpenAsync(ct))
            batchId = await c.QuerySingleAsync<string>("SELECT batch_id FROM job WHERE job_type = 'PIN_CASE_PAGES'");
        var view = (await casePages.JobAsync(caseId, ct))!;
        Assert.Equal((JobStatus.DeadLetter, 1), (dead.Status, dead.AttemptCount));
        Assert.Equal(new PageReadingJob(dead.JobId, batchId, "DEAD_LETTER", null, "EXCEPTION:PlatformRequestRejectedException"), view);
        refused.Refusing = false;

        Assert.Equal(1, await worker.RerunAsync(view.BatchId, ct));
        var done = await RunUntilDoneAsync(worker, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        Assert.Equal([(Id(1), "READ", "PINNED")], (await RevisionAsync(caseId, 2, ct)).Result.RequestedPages!.Select(p => (p.PageId, Outcome(p).Status, Outcome(p).Use)));
        Assert.Equal([Id(1)], (await RevisionAsync(caseId, 2, ct)).Result.Pages!.Select(p => p.PageId));
    }

    // A page refused (robots.txt), one failed (a transient problem on its last attempt) and one whose fetch never ends: once
    // CasePages:MaxWaitMinutes (60) is over, the job pins the page read and names the three by code, unpinned.
    [Fact]
    public async Task A_refused_a_failed_and_a_never_settled_page_are_named_by_code_and_not_pinned()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        _web[Url(3)] = new PageFetch(Url(3), null, null, null, null, PageProblems.Unreachable, Transient: true);
        var pages = Pages();
        var casePages = CasePages(pages);
        var worker = Worker(pages, casePages, maxAttempts: 1);
        var caseId = await CreateAsync(casePages, [Url(1), Url(2), Url(3), Url(4)], ct);
        Assert.Equal([("PENDING", null), ("PENDING", null), ("PENDING", null), ("PENDING", null)], (await RevisionAsync(caseId, 1, ct)).Result.RequestedPages!.Select(Outcome));
        await DueAsync(JobTypes.FetchPage, T0.AddYears(10), "/a/4", ct);

        await worker.RunOnceAsync(ct);
        await worker.RunOnceAsync(ct);
        Assert.Equal((JobStatus.Pending, CasePagesService.PagesPending, 1), ((await JobAsync(caseId, ct))!.Status, (await JobAsync(caseId, ct))!.ErrorCode, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));

        _clock.Advance(TimeSpan.FromMinutes(60));
        var done = await RunUntilDoneAsync(worker, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        var second = await RevisionAsync(caseId, 2, ct);
        Assert.Equal([("READ", "PINNED"), ("REFUSED", "PAGE_NOT_READ"), ("FAILED", "PAGE_NOT_READ"), ("PENDING", "PAGE_NOT_SETTLED")],
            second.Result.RequestedPages!.Select(Outcome));
        Assert.Equal([Id(1), Id(2), Id(3), Id(4)], second.Result.RequestedPages!.Select(p => p.PageId));
        Assert.Equal([Id(1)], second.Result.Pages!.Select(p => p.PageId));
        Assert.Equal([Id(1)], second.Lineage!.Pages!.Select(p => p.PageId));
    }

    // Run again after its revision (a lease lost after the write), the job finds its pages settled in the input: no second
    // revision, and it names the one it wrote.
    [Fact]
    public async Task The_job_run_twice_writes_one_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var pages = Pages();
        var casePages = CasePages(pages);
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        var done = await RunUntilDoneAsync(Worker(pages, casePages), caseId, ct);
        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));

        var again = await casePages.RunAsync(await PayloadAsync(ct), () => Task.CompletedTask, lastAttempt: true, ct);

        Assert.Equal((caseId, (int?)2), again);
        Assert.Equal(2, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    // A job naming no page pins nothing: its payload is malformed, dead-lettered at once.
    [Fact]
    public async Task A_job_naming_no_page_is_dead_lettered_as_an_invalid_payload()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var casePages = CasePages(pages);
        await _jobs.EnqueueAsync("j1", JobTypes.PinCasePages, "b1", "k1", $"{{\"caseId\":\"c1\",\"pageIds\":[],\"requestedAt\":\"{T0:O}\"}}", T0, ct);

        Assert.Equal(1, await Worker(pages, casePages).RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
        Assert.Equal((JobStatus.DeadLetter, BatchService.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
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

        Assert.Equal((JobStatus.Succeeded, caseId, (int?)2, 2), (done.Status, done.CaseId, done.AnalysisRevision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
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

        public async Task<CaseRecord?> GetAsync(string caseId, CancellationToken ct)
        {
            var read = await inner.GetAsync(caseId, ct);
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(string caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(string caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(string caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(string? subjectRef, string? triggerEventId, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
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
