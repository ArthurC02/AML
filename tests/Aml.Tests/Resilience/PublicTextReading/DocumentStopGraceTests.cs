using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(DocumentStore), typeof(DocumentReceiver))]
public sealed class DocumentStopGraceTests : DocumentStopTestBase
{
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

        clock.Advance(PageFetcher.JobMissingAfter - TimeSpan.FromTicks(1));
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
        clock.Advance(PageFetcher.JobMissingAfter);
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
