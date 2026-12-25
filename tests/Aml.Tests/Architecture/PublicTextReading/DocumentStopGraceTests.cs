using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentStore), typeof(DocumentReceiver))]
public sealed class DocumentStopGraceTests : IDisposable
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly DocumentId DocumentId = DocumentId.Of(Url);

    private readonly TestDatabase _stopped = new();
    private readonly TestDatabase _uninterrupted = new();

    public void Dispose()
    {
        _stopped.Dispose();
        _uninterrupted.Dispose();
    }

    private static LocalDocuments Documents(TestDatabase db, TimeProvider clock) => new(new DocumentStore(db.Db),
        (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), clock);

    private static async Task<string[]> StateAsync(TestDatabase db, CancellationToken ct)
    {
        await using var c = await db.Db.OpenAsync(ct);
        var documents = await c.QueryAsync<string>("SELECT document_id || '|' || status || '|' || requested_at || '|' || IFNULL(job_id, '') || '|' || IFNULL(batch_id, '') || '|' || transient || '|' || IFNULL(fetched_at, '') FROM document ORDER BY document_id");
        var jobs = await c.QueryAsync<string>("SELECT job_id || '|' || batch_id || '|' || idempotency_key || '|' || status || '|' || payload || '|' || priority || '|' || " +
            "attempt_count || '|' || created_at || '|' || next_attempt_at || '|' || IFNULL(case_id, '') FROM job WHERE job_type = 'FETCH_PAGE' ORDER BY job_id");
        return [.. documents, .. jobs];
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

    [Fact]
    public async Task The_upkeep_queues_a_stranded_document_s_job_once_and_only_after_the_grace()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var stopped = Documents(_stopped, clock);
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);
        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        await RestartAsync(_stopped, ct);
        var half = await StateAsync(_stopped, ct);
        await Documents(_uninterrupted, new ManualTimeProvider(T0)).SubmitAsync([Url], transient: false, ct);

        clock.Advance(PageFetcher.StrandedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(0, await stopped.Fetcher.QueueStrandedAsync(ct));
        Assert.Equal(half, await StateAsync(_stopped, ct));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, await stopped.Fetcher.QueueStrandedAsync(ct));
        Assert.Equal(0, await stopped.Fetcher.QueueStrandedAsync(ct));

        Assert.Equal(await StateAsync(_uninterrupted, ct), await StateAsync(_stopped, ct));
    }

    [Fact]
    public async Task A_document_marked_without_its_job_is_queued_and_fetched_by_the_worker_with_no_submit()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var stopped = Documents(_stopped, clock);
        await StopBeforeAsync(_stopped, "INSERT ON job", ct);
        await Assert.ThrowsAsync<SqliteException>(() => stopped.SubmitAsync([Url], transient: false, ct));
        await RestartAsync(_stopped, ct);
        var jobId = (await stopped.StoredAsync(DocumentId, ct)).JobId;
        var worker = new JobDispatcher(JobStoreExtensions.Jobs(_stopped.Db), new BatchOptions(), clock, stopped.Fetcher);

        var reading = stopped.GetAllAsync([DocumentId], TimeSpan.FromMinutes(10), ct).ToListAsync(ct).AsTask();
        await PollSetAsync(clock, ct);
        clock.Advance(PageFetcher.StrandedAfter);
        await PollSetAsync(clock, ct);
        await worker.RunOnceAsync(ct);
        clock.Advance(DocumentReceiver.SettlePoll);

        var settled = Assert.Single(await reading.WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, ct));
        Assert.Equal((DocumentId, DocumentStatus.Read, jobId), (settled.DocumentId, settled.Record?.Status, (await stopped.StoredAsync(DocumentId, ct)).JobId));
        await using var c = await _stopped.Db.OpenAsync(ct);
        Assert.Equal([$"{jobId}|SUCCEEDED"], await c.QueryAsync<string>("SELECT job_id || '|' || status FROM job"));
    }

    private static Task<bool> PollSetAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.FiresWithin(DocumentReceiver.SettlePoll)), set => set, "the read to wait for its next poll", ct);
}
