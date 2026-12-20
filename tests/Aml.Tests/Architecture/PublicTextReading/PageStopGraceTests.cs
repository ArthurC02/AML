using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Pages;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The page store's upkeep (external-sources.md#where-the-page-lives): a page left without its job is queued once and
/// only after the grace, fetched by the worker with no submit, and put under the job that holds its key: another job,
/// a finished one or one still to run.
/// </summary>
[Architecture(typeof(PageStore), typeof(PageReceiver))]
public sealed class PageStopGraceTests : IDisposable
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly PageId PageId = PageId.Of(Url);

    private readonly TestDatabase _stopped = new();
    private readonly TestDatabase _uninterrupted = new();

    public void Dispose()
    {
        _stopped.Dispose();
        _uninterrupted.Dispose();
    }

    private static LocalPages Pages(TestDatabase db, TimeProvider clock) => new(new PageStore(db.Db),
        (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), clock);

    // Every column the operations write, of the page rows and of the FETCH_PAGE job rows.
    private static async Task<string[]> StateAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        var pages = await c.QueryAsync<string>("SELECT page_id || '|' || status || '|' || requested_at || '|' || IFNULL(job_id, '') || '|' || IFNULL(batch_id, '') || '|' || transient || '|' || IFNULL(fetched_at, '') FROM web_page ORDER BY page_id");
        var jobs = await c.QueryAsync<string>("SELECT job_id || '|' || batch_id || '|' || idempotency_key || '|' || status || '|' || payload || '|' || priority || '|' || " +
            "attempt_count || '|' || created_at || '|' || next_attempt_at || '|' || IFNULL(case_id, '') FROM job WHERE job_type = 'FETCH_PAGE' ORDER BY job_id");
        return [.. pages, .. jobs];
    }

    private static async Task StopBeforeAsync(TestDatabase db, string write, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync($"CREATE TRIGGER stop BEFORE {write} BEGIN SELECT RAISE(ABORT, 'stopped'); END;");
    }

    private static async Task RestartAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        await c.ExecuteAsync("DROP TRIGGER stop");
    }

    // Run before PageFetcher.StrandedAfter, the upkeep queues nothing (a live submit may be between its two writes); after it,
    // the job of the uninterrupted submit; run again, nothing more.
    [Fact]
    public async Task The_upkeep_queues_a_stranded_page_s_job_once_and_only_after_the_grace()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var stopped = Pages(_stopped, clock);
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);
        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        await RestartAsync(_stopped, ct);
        var half = await StateAsync(_stopped, ct);
        await Pages(_uninterrupted, new ManualTimeProvider(T0)).SubmitAsync([Url], transient: false, ct);

        clock.Advance(PageFetcher.StrandedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(0, await stopped.Fetcher.QueueStrandedAsync(ct));
        Assert.Equal(half, await StateAsync(_stopped, ct));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, await stopped.Fetcher.QueueStrandedAsync(ct));
        Assert.Equal(0, await stopped.Fetcher.QueueStrandedAsync(ct));

        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }

    // The same stop with no submit after it: the job worker's next round past PageFetcher.StrandedAfter queues the job under
    // the id the page names and runs it, and a read waiting on the page receives it settled.
    [Fact]
    public async Task A_page_marked_without_its_job_is_queued_and_fetched_by_the_worker_with_no_submit()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var stopped = Pages(_stopped, clock);
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);
        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        await RestartAsync(_stopped, ct);
        var jobId = (await stopped.StoredAsync(PageId, ct)).JobId;
        var worker = new JobDispatcher(JobStoreExtensions.Jobs(_stopped.Db), new BatchOptions(), clock, stopped.Fetcher);

        var reading = stopped.GetAllAsync([PageId], TimeSpan.FromMinutes(10), ct).ToListAsync(ct).AsTask();
        await PollSetAsync(clock, ct);
        clock.Advance(PageFetcher.StrandedAfter);
        await PollSetAsync(clock, ct);
        await worker.RunOnceAsync(ct);
        clock.Advance(PageReceiver.SettlePoll);

        // Real time bounds only a failure: a page that never arrives would otherwise leave the read polling the manual clock.
        var settled = Assert.Single(await reading.WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, ct));
        Assert.Equal((PageId, PageStatus.Read, jobId), (settled.PageId, settled.Page?.Status, (await stopped.StoredAsync(PageId, ct)).JobId));
        await using var c = await _stopped.Db.OpenAsync(ct);
        Assert.Equal([$"{jobId}|SUCCEEDED"], await c.QueryAsync<string>("SELECT job_id || '|' || status FROM job"));
    }

    // A page PENDING under an id with no job, while a job under another id holds the day's key (a store written before job ids
    // followed from the key): the upkeep, or the next submit, puts the page under that job, queues no second job, and run
    // again changes nothing; the job then stores the page's outcome.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_whose_key_is_held_by_another_job_goes_under_that_job(bool bySubmit)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        await pages.SubmitAsync([Url], transient: false, ct);
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET job_id = 'j-earlier', batch_id = 'b-earlier'");
        clock.Advance(PageFetcher.StrandedAfter);
        var repairs = new List<int>();
        async Task RepairAsync()
        {
            if (bySubmit) await pages.SubmitAsync([Url], transient: false, ct);
            else repairs.Add(await pages.Fetcher.QueueStrandedAsync(ct));
        }

        await RepairAsync();
        var repaired = await StateAsync(_stopped, ct);
        // Run again: the upkeep changes nothing; a submit marks the page anew (its request time) and puts it back under the job.
        await RepairAsync();

        Assert.Equal(bySubmit ? [] : [1, 0], repairs);
        Assert.Equal(repaired.Skip(bySubmit ? 1 : 0), (await StateAsync(_stopped, ct)).Skip(bySubmit ? 1 : 0));
        Assert.Equal(2, repaired.Length); // the page and the one job
        var stored = await pages.StoredAsync(PageId, ct);
        Assert.Equal(((JobId?)new JobId("j-earlier"), (BatchId?)new BatchId("b-earlier")), (stored.JobId, stored.BatchId));
        await new JobDispatcher(JobStoreExtensions.Jobs(_stopped.Db), new BatchOptions(), clock, pages.Fetcher).RunOnceAsync(ct);
        Assert.Equal(PageStatus.Read, (await pages.GetAsync(PageId, ct))!.Status);
    }

    // The same, the job holding the key finished: put under it as it is, the page would stay PENDING with nothing to run it.
    // The upkeep queues that job again (a fresh budget, due at the page's request), the worker's round fetches the page under
    // it, and a second upkeep finds nothing.
    [Theory]
    [InlineData("SUCCEEDED", null)]
    [InlineData("DEAD_LETTER", "TIMEOUT")]
    public async Task A_page_whose_key_is_held_by_a_finished_job_is_fetched_under_that_job(string finished, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        await pages.SubmitAsync([Url], transient: false, ct);
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET job_id = 'j-earlier', batch_id = 'b-earlier', status = @finished, attempt_count = 3, release_count = 1, " +
                "error_code = @errorCode, completed_at = '2026-11-04T00:00:30.0000000+00:00'", new { finished, errorCode });
        clock.Advance(PageFetcher.StrandedAfter);

        Assert.Equal(1, await pages.Fetcher.QueueStrandedAsync(ct));
        var repaired = await StateAsync(_stopped, ct);
        Assert.Equal(0, await pages.Fetcher.QueueStrandedAsync(ct));
        Assert.Equal(repaired, await StateAsync(_stopped, ct));
        await new JobDispatcher(JobStoreExtensions.Jobs(_stopped.Db), new BatchOptions(), clock, pages.Fetcher).RunOnceAsync(ct);

        var page = await pages.StoredAsync(PageId, ct);
        Assert.Equal((PageStatus.Read, (JobId?)new JobId("j-earlier"), (BatchId?)new BatchId("b-earlier")), (page.Page.Status, page.JobId, page.BatchId));
        await using var read = await _stopped.Db.OpenAsync(ct);
        Assert.Equal(["j-earlier|SUCCEEDED|1|0|"], await read.QueryAsync<string>(
            "SELECT job_id || '|' || status || '|' || attempt_count || '|' || release_count || '|' || IFNULL(error_code, '') FROM job"));
        Assert.Equal(0, await pages.Fetcher.QueueStrandedAsync(ct));
    }

    // The job holding the key still to run (PENDING after a failed attempt, or RUNNING under another worker's lease): the page
    // goes under it, and the job row is left exactly as it was, since that job stores the page's outcome itself.
    [Theory]
    [InlineData("PENDING", null, null)]
    [InlineData("RUNNING", "w-other", "2026-11-04T00:06:00.0000000+00:00")]
    public async Task A_page_whose_key_is_held_by_a_job_still_to_run_goes_under_it_and_leaves_the_job_alone(string status, string? leaseOwner, string? leaseExpiry)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        await pages.SubmitAsync([Url], transient: false, ct);
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync("UPDATE job SET job_id = 'j-earlier', batch_id = 'b-earlier', status = @status, attempt_count = 1, release_count = 1, error_code = 'TIMEOUT', " +
                "lease_owner = @leaseOwner, lease_expiry = @leaseExpiry, next_attempt_at = '2026-11-04T00:00:20.0000000+00:00'", new { status, leaseOwner, leaseExpiry });
        var job = await JobRowsAsync(_stopped, ct);
        clock.Advance(PageFetcher.StrandedAfter);

        Assert.Equal(1, await pages.Fetcher.QueueStrandedAsync(ct));

        var page = await pages.StoredAsync(PageId, ct);
        Assert.Equal((PageStatus.Pending, (JobId?)new JobId("j-earlier"), (BatchId?)new BatchId("b-earlier")), (page.Page.Status, page.JobId, page.BatchId));
        Assert.Equal([$"j-earlier|{status}|1|1|{leaseOwner}|{leaseExpiry}|2026-11-04T00:00:20.0000000+00:00|TIMEOUT|"], job);
        Assert.Equal(job, await JobRowsAsync(_stopped, ct));
    }

    // Every column of the job rows a requeue could change.
    private static async Task<string[]> JobRowsAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        return [.. await c.QueryAsync<string>("SELECT job_id || '|' || status || '|' || attempt_count || '|' || release_count || '|' || IFNULL(lease_owner, '') || '|' || " +
            "IFNULL(lease_expiry, '') || '|' || next_attempt_at || '|' || IFNULL(error_code, '') || '|' || IFNULL(completed_at, '') FROM job ORDER BY job_id")];
    }

    private static Task<bool> PollSetAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.FiresWithin(PageReceiver.SettlePoll)), set => set, "the read to wait for its next poll", ct);
}
