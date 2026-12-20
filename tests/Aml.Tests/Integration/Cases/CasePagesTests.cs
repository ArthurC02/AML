using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// A Case's URLs (pageUrls, external-sources.md#received-url-source-2) on SQLite: all URLs submitted in one call, the pages
/// already READ pinned in the first revision, the others by the Case's PIN_CASE_PAGES job as one new revision once their own
/// FETCH_PAGE jobs end or its wait is over. Pages served from memory; invented names.
/// </summary>
[Integration(typeof(CasePagesService))]
public sealed class CasePagesTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly PageStore _pageStore;
    private readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);

    public CasePagesTests() => _pageStore = new PageStore(_db);

    private static string Url(int n) => $"https://{Host}/a/{n}";

    private static PageId Id(int n) => PageId.Of(Url(n));

    // Pages 1 and 2 in the order of their ids (b79d… before e622…), as their snapshot files are read.
    private static readonly PageId[] Both = [Id(2), Id(1)];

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

    // The pages read ahead, as POST /api/pages and their FETCH_PAGE jobs do.
    private async Task ReadAheadAsync(LocalPages pages, CasePagesService casePages, CancellationToken ct, params int[] n)
    {
        await pages.SubmitAsync([.. n.Select(Url)], transient: false, ct);
        await Worker(pages, casePages).RunOnceAsync(ct);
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
        Assert.Equal((JobStatus.Pending, (CaseId?)caseId, (int?)null), (queued.Status, queued.CaseId, queued.AnalysisRevision));
        var payload = await PayloadAsync(ct);
        Assert.Equal((caseId, T0), (payload.CaseId, payload.RequestedAt));
        Assert.Equal([Id(2)], payload.PageIds);

        var done = await RunUntilDoneAsync(Worker(pages, casePages), caseId, ct);

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, 2, (string?)null), (done.Status, done.CaseId, done.AnalysisRevision, done.ErrorCode));
        var second = await RevisionAsync(caseId, 2, ct);
        Assert.Equal([("READ", "PINNED"), ("READ", "PINNED")], second.Result.RequestedPages!.Select(Outcome));
        Assert.Equal(Both, second.Result.Pages!.Select(p => p.PageId));
        Assert.Equal(Both, second.Lineage!.Pages!.Select(p => p.PageId));
        Assert.Contains(second.Result.Hits, h => h.Profile.ProfileKey.ToString() == $"WEB:{Id(2)}-1");
    }

    /// <summary>The pages of <paramref name="inner"/>, the platform refusing every many-page read while <see cref="Refusing"/> is set.</summary>
    private sealed class Refused(IReceivedPages inner) : IReceivedPages
    {
        public bool Refusing { get; set; }

        public Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct) =>
            inner.SubmitAsync(canonicalUrls, transient, ct);

        public IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<PageId> pageIds, TimeSpan wait, CancellationToken ct) =>
            Refusing ? throw new Aml.Core.SharedKernel.PlatformRequestRejectedException("HTTP 400") : inner.GetAllAsync(pageIds, wait, ct);

        public Task<PageRecord?> GetAsync(PageId pageId, CancellationToken ct) => inner.GetAsync(pageId, ct);

        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => inner.ReleaseAsync(pageIds, ct);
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
        Assert.Equal(new PageReadingJob(dead.JobId, new BatchId(batchId), "DEAD_LETTER", null, "EXCEPTION:PlatformRequestRejectedException"), view);
        refused.Refusing = false;

        Assert.Equal(1, await Batches(_clock).RerunAsync(view.BatchId, ct));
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

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    // A stored job without a batch id cannot be rerun by its batch: the Case's views name no page reading job.
    [Fact]
    public async Task A_job_stored_without_a_batch_is_no_page_reading_job_of_the_case()
    {
        var ct = TestContext.Current.CancellationToken;
        var casePages = CasePages(Pages());
        var caseId = await CreateAsync(casePages, [Url(1)], ct);
        Assert.NotNull(await casePages.JobAsync(caseId, ct));
        await _db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(
            "UPDATE job SET batch_id = NULL WHERE job_type = 'PIN_CASE_PAGES'", transaction: tx, cancellationToken: ct)), ct);

        Assert.Null(await casePages.JobAsync(caseId, ct));
        Assert.NotNull(await JobAsync(caseId, ct));
    }

    // A job naming no Case, its caseId missing or null, is a missing field: dead-lettered at once.
    [Theory]
    [InlineData("")]
    [InlineData("\"caseId\":null,")]
    public async Task A_job_naming_no_case_is_dead_lettered_as_an_invalid_payload(string caseId)
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = Pages();
        var casePages = CasePages(pages);
        await _jobs.EnqueueAsync("j1", JobTypes.PinCasePages, "b1", "k1", $"{{{caseId}\"pageIds\":[\"{Id(1)}\"],\"requestedAt\":\"{T0:O}\"}}", T0, ct);

        Assert.Equal(1, await Worker(pages, casePages).RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }
}
