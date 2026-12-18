using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Pages;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// The page store's writes with no transaction between them (external-sources.md#where-the-page-lives): a host stopped
/// between two writes of one operation, shown by a trigger that refuses the second, leaves a state the next request (or, for a
/// page left without its job, the job worker's upkeep) completes to the state an uninterrupted run leaves; run again, each
/// operation changes nothing more. The upkeep after its grace is PageStopGraceTests; a fetch stored before its job
/// completed is PageRetryTests.A_job_replayed_after_its_page_was_stored_stores_one_page_with_the_same_result.
/// </summary>
[Integration(typeof(PageStore), typeof(PageReceiver))]
public sealed class PageStopTests : IDisposable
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

    // The page marked PENDING under its job, the job not queued: the page reads PENDING, and the same URL submitted again
    // queues the job under the id the page names, answering as the first submit would have.
    [Fact]
    public async Task A_page_marked_without_its_job_is_queued_by_the_next_submit()
    {
        var ct = TestContext.Current.CancellationToken;
        var stopped = Pages(_stopped, new ManualTimeProvider(T0));
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);

        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        var half = await StateAsync(_stopped, ct);
        await RestartAsync(_stopped, ct);
        var receipt = Assert.Single(await stopped.SubmitAsync([Url], transient: false, ct));
        var uninterrupted = Assert.Single(await Pages(_uninterrupted, new ManualTimeProvider(T0)).SubmitAsync([Url], transient: false, ct));

        Assert.Equal([$"{PageId}|PENDING"], half.Select(s => string.Join('|', s.Split('|')[..2]))); // the page, no job
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
        Assert.Equal((new PageReceipt(PageId, Url, PageStatus.Pending, T0), uninterrupted), (receipt, uninterrupted));
        var page = await stopped.StoredAsync(PageId, ct);
        Assert.Contains($"{page.JobId}|{page.BatchId}|FETCH_PAGE:{PageId}:2026-11-04|PENDING|", (await StateAsync(_stopped, ct))[1], StringComparison.Ordinal);

        await stopped.SubmitAsync([Url], transient: false, ct);
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }

    // Every column of the job rows a requeue could change.
    private static async Task<string[]> JobRowsAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        return [.. await c.QueryAsync<string>("SELECT job_id || '|' || status || '|' || attempt_count || '|' || release_count || '|' || IFNULL(lease_owner, '') || '|' || " +
            "IFNULL(lease_expiry, '') || '|' || next_attempt_at || '|' || IFNULL(error_code, '') || '|' || IFNULL(completed_at, '') FROM job ORDER BY job_id")];
    }

    // Page.RequeueFetchJob queues a finished job again only where its page is PENDING under the id given: a page already
    // READ under the finished job that holds its key leaves that job finished.
    [Fact]
    public async Task A_finished_job_holding_a_key_stays_finished_when_its_page_is_not_pending_under_the_id_given()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        await pages.SubmitAsync([Url], transient: false, ct);
        await new JobDispatcher(JobStoreExtensions.Jobs(_stopped.Db), new BatchOptions(), clock, pages.Fetcher).RunOnceAsync(ct);
        var page = await pages.StoredAsync(PageId, ct);
        var job = await JobRowsAsync(_stopped, ct);

        await using var c = await _stopped.Db.OpenAsync(ct);
        var requeued = await c.ExecuteAsync(_stopped.Db.Sql["Page.RequeueFetchJob"],
            new { pageId = PageId.ToString(), jobId = "j-other", idempotencyKey = $"FETCH_PAGE:{PageId}:2026-11-04", now = "2026-11-04T00:01:00.0000000+00:00" });

        Assert.Equal((PageStatus.Read, 0), (page.Page.Status, requeued));
        Assert.StartsWith($"{page.JobId}|SUCCEEDED|1|0|", Assert.Single(job), StringComparison.Ordinal);
        Assert.Equal(job, await JobRowsAsync(_stopped, ct));
    }

    // A page PENDING under its job, a page READ with its job, and a page READ whose jobs went (a removal stopped before the
    // page): the upkeep queues nothing and changes nothing.
    [Fact]
    public async Task The_upkeep_leaves_a_page_with_its_job_and_a_settled_page_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        await pages.SubmitAsync(["https://news.example.test/a/2"], transient: false, ct);
        foreach (var url in new[] { Url, "https://news.example.test/a/3" })
        {
            var queued = await pages.SubmittedPageAsync(url, transient: true, ct);
            await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        }
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync($"DELETE FROM job WHERE idempotency_key LIKE 'FETCH_PAGE:{PageId}:%'");
        var before = await StateAsync(_stopped, ct);
        clock.Advance(PageReceiver.MaxAge);

        Assert.Equal(0, await pages.Fetcher.QueueStrandedAsync(ct));

        Assert.Equal(before, await StateAsync(_stopped, ct));
    }

    // Two transient pages past the bound, found by one removal; while it deletes the first page's job, the second is requested
    // again (its request time refreshed) or submitted kept. The first page goes with its job; the second stays, with its job.
    [Theory]
    [InlineData("requested_at = '2026-11-05T00:00:02.0000000Z'")]
    [InlineData("transient = 0")]
    public async Task A_page_requested_again_or_kept_after_the_removal_found_it_stays_with_its_job(string meanwhile)
    {
        var ct = TestContext.Current.CancellationToken;
        const string Second = "https://news.example.test/a/2";
        var secondId = PageId.Of(Second).ToString();
        var clock = new ManualTimeProvider(T0);
        var pages = Pages(_stopped, clock);
        foreach (var url in new[] { Url, Second })
        {
            var queued = await pages.SubmittedPageAsync(url, transient: true, ct);
            await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
            clock.Advance(TimeSpan.FromSeconds(1));
        }
        clock.Advance(PageReceiver.MaxAge);
        await using (var c = await _stopped.Db.OpenAsync(ct))
            await c.ExecuteAsync($"CREATE TRIGGER meanwhile BEFORE DELETE ON job WHEN OLD.idempotency_key LIKE 'FETCH_PAGE:{PageId}:%' " +
                $"BEGIN UPDATE web_page SET {meanwhile} WHERE page_id = '{secondId}'; END;");
        var second = (await StateAsync(_stopped, ct)).Where(s => s.Contains(secondId, StringComparison.Ordinal)).ToList();

        await pages.ReleaseAsync([], ct);

        var left = await StateAsync(_stopped, ct);
        Assert.Equal(2, left.Length); // the second page and its job
        Assert.All(left, s => Assert.Contains(secondId, s, StringComparison.Ordinal));
        Assert.Equal(second[1], left[1]);
    }

    // A transient page READ removed, by its release or by the one-day bound: its jobs deleted, the page not. Meanwhile the page
    // is answered as stored; the next release or submit removes it, and the same URL is then queued anew as after an
    // uninterrupted removal. Run again, the removal changes nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_whose_jobs_went_before_it_is_removed_by_the_next_removal(bool released)
    {
        var ct = TestContext.Current.CancellationToken;
        const string Other = "https://news.example.test/a/2";
        var clocks = (Stopped: new ManualTimeProvider(T0), Uninterrupted: new ManualTimeProvider(T0));
        var (stopped, uninterrupted) = (Pages(_stopped, clocks.Stopped), Pages(_uninterrupted, clocks.Uninterrupted));
        foreach (var pages in new[] { stopped, uninterrupted })
        {
            var queued = await pages.SubmittedPageAsync(Url, transient: true, ct);
            await pages.FetchAsync(new PageJob(PageId, Url), (await pages.StoredAsync(queued.PageId, ct)).JobId!, lastAttempt: true, () => Task.CompletedTask, ct);
        }
        if (!released)
        {
            clocks.Stopped.Advance(PageReceiver.MaxAge);
            clocks.Uninterrupted.Advance(PageReceiver.MaxAge);
        }
        Task RemoveAsync(LocalPages pages) => released ? pages.ReleaseAsync([PageId], ct) : pages.SubmitAsync([Other], transient: false, ct);

        await StopBeforeAsync(_stopped, "DELETE ON web_page", ct);
        await Assert.ThrowsAsync<SqliteException>(() => RemoveAsync(stopped));
        var half = await StateAsync(_stopped, ct);
        await RestartAsync(_stopped, ct);
        if (released) Assert.Equal(PageStatus.Read, (await stopped.SubmitOneAsync(Url, transient: true, ct)).Status);
        await RemoveAsync(stopped);
        await RemoveAsync(uninterrupted);

        Assert.Equal([$"{PageId}|READ"], half.Select(s => string.Join('|', s.Split('|')[..2]))); // the page, no job
        var removed = await StateAsync(_uninterrupted, ct);
        Assert.Equal(released ? 0 : 2, removed.Length); // after the bound: the other page queued, and its job
        Assert.Equal(removed, await StateAsync(_stopped, ct));
        await RemoveAsync(stopped);
        Assert.Equal(removed, await StateAsync(_stopped, ct));
        Assert.Equal(PageStatus.Pending, (await stopped.SubmitOneAsync(Url, transient: true, ct)).Status);
        Assert.Equal(PageStatus.Pending, (await uninterrupted.SubmitOneAsync(Url, transient: true, ct)).Status);
        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }
}
