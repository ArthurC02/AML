using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Host;

/// <summary>
/// Jobs on the job table: an unreadable payload dead-lettered at once, a batch item's Case taking its job's id, every
/// write replayable, and a finished job taking no further outcome.
/// </summary>
[Integration(typeof(JobDispatcher), typeof(JobStore))]
public sealed class JobControlTests : ServiceTestBase
{
    [Theory]
    [InlineData(JobTypes.AnalyzeCase, "not json")]
    [InlineData(JobTypes.AnalyzeCase, "{}")]
    [InlineData(JobTypes.AnalyzeCase, "null")]
    [InlineData("UNKNOWN_KIND", "{}")]
    // A stored row of a kind this build does not run (decisions.md#application-persistence-and-batch).
    [InlineData("REANALYZE_CASE", "{\"jobId\":\"j1\",\"caseId\":\"c1\",\"profileId\":\"90000011\",\"profileKey\":\"DJ:90000011\",\"version\":2}")]
    public async Task An_unreadable_payload_dead_letters_at_once(string jobType, string payload)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", jobType, "b1", "k1", payload, T0, ct);
        var dispatcher = Dispatcher();
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        Assert.Equal(0, await dispatcher.RunOnceAsync(ct)); // never claimed again
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    [Fact]
    public async Task A_batch_items_Case_takes_its_jobs_id_so_a_replay_stores_the_same_Case()
    {
        var ct = TestContext.Current.CancellationToken;
        var (batch, dispatcher) = (Batches(), Dispatcher());
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-12", "event-12", CaseFiles())], ct);
        await using var conn = await _db.OpenAsync(ct);
        var payload = await conn.QuerySingleAsync<string>("SELECT payload FROM job");
        await dispatcher.RunOnceAsync(ct);
        var first = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Succeeded, (CaseId?)new CaseId(first.JobId.Value)), (first.Status, first.CaseId));

        // A power loss took the job's outcome, the clearing of its payload with it, but kept its Case: the job is due again and runs again.
        await conn.ExecuteAsync("UPDATE job SET status = 'PENDING', case_id = NULL, analysis_revision = NULL, completed_at = NULL, payload = @payload WHERE job_id = @id",
            new { id = first.JobId.ToString(), payload });
        await dispatcher.RunOnceAsync(ct);

        var replayed = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Succeeded, (CaseId?)new CaseId(first.JobId.Value), 1), (replayed.Status, replayed.CaseId, replayed.AnalysisRevision));
        Assert.Equal(1, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM aml_case"));
    }

    [Fact]
    public async Task Every_write_a_job_makes_is_replayable()
    {
        var ct = TestContext.Current.CancellationToken;
        var seen = new System.Collections.Concurrent.ConcurrentBag<(string Call, bool Replayable)>();
        var queue = Record<IJobStore>(_jobs, seen);
        var dispatcher = new JobDispatcher(queue, new BatchOptions(), TimeProvider.System,
            new CaseAnalysisJob(new CaseService(Record<ICaseStore>(_cases, seen), TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)), new TxtCaseReader()));
        await new BatchService(queue, TimeProvider.System).SubmitAsync([new BatchItemRequest("subject-13", "event-13", CaseFiles())], ct);
        seen.Clear();
        await dispatcher.RunOnceAsync(ct);

        Assert.Contains(seen, s => s.Call == nameof(ICaseStore.AcceptAnalysisAsync));
        Assert.Contains(seen, s => s.Call == nameof(IJobStore.CompleteAsync));
        Assert.All(seen, s => Assert.True(s.Replayable, s.Call));
    }

    private static T Record<T>(T inner, System.Collections.Concurrent.ConcurrentBag<(string, bool)> seen) where T : class
    {
        var proxy = System.Reflection.DispatchProxy.Create<T, Recording<T>>();
        ((Recording<T>)(object)proxy).Attach(inner, seen);
        return proxy;
    }

    /// <summary>Records, for each call, whether it was made in a replayable flow.</summary>
    public class Recording<T> : System.Reflection.DispatchProxy where T : class
    {
        private T _inner = null!;
        private System.Collections.Concurrent.ConcurrentBag<(string, bool)> _seen = null!;

        internal void Attach(T inner, System.Collections.Concurrent.ConcurrentBag<(string, bool)> seen) => (_inner, _seen) = (inner, seen);

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            _seen.Add((targetMethod!.Name, WriteDurability.IsReplayable));
            return targetMethod.Invoke(_inner, args);
        }
    }

    [Fact]
    public async Task A_finished_job_takes_no_further_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct);
        Assert.True(await _jobs.CompleteAsync(new("j1"), "a", new CaseId("c"), 1, T0, ct));
        Assert.False(await _jobs.FailAsync(new("j1"), "a", true, "X", T0, T0, ct));
        Assert.Null(await _jobs.ReleaseAsync(new("j1"), "a", 5, 3, T0, ct));
        Assert.Equal((JobStatus.Succeeded, (CaseId?)new CaseId("c")), Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct)) is var i ? (i.Status, i.CaseId) : default);
    }

    // aml.job.attempts as the worker counts a job the store dead-letters itself: once, as DEAD_LETTER with the store's error
    // code; a job it only puts back is RECLAIMED or RELEASED, with no error code. FlowMeasurements keeps the measurements of
    // this test's flow only (the worker's job tasks inherit it), so other tests' jobs are never counted here.

}
