using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Pages;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The page store's upkeep (external-sources.md#where-the-page-lives): a page left without its job is queued once and
/// only after the grace, and fetched by the worker with no submit.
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

    private static Task<bool> PollSetAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.FiresWithin(PageReceiver.SettlePoll)), set => set, "the read to wait for its next poll", ct);
}
