using Aml.Infra.Jobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(JobDispatcher), typeof(JobStore))]
public sealed class JobControlTests : ServiceTestBase
{
    [Theory]
    [InlineData(JobTypes.AnalyzeCase, "not json")]
    [InlineData(JobTypes.AnalyzeCase, "{}")]
    [InlineData(JobTypes.AnalyzeCase, "null")]
    public async Task An_unreadable_payload_dead_letters_at_once(string jobType, string payload)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", jobType, "k1", payload, T0, ct);
        var dispatcher = Dispatcher();
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        Assert.Equal(0, await dispatcher.RunOnceAsync(ct));
        var item = Assert.Single(await _db.JobsAsync(ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    [Fact]
    public async Task An_analysis_ends_its_job_in_the_write_of_its_revision_so_a_crash_leaves_both_or_neither()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseId = await _cases.QueueCaseAsync("subject-12", "event-12", CaseFiles(), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("CREATE TRIGGER crash BEFORE UPDATE OF status ON job WHEN NEW.status = 'SUCCEEDED' BEGIN SELECT RAISE(ABORT, 'crash'); END;");
        await Dispatcher().RunOnceAsync(ct);
        Assert.Equal((0, JobStatus.Pending), ((await _cases.GetAsync(caseId, ct))!.CurrentRevision, (await _db.AnalysisJobAsync(caseId, ct)).Status));

        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("DROP TRIGGER crash; UPDATE job SET next_attempt_at = created_at");
        await Dispatcher().RunOnceAsync(ct);

        var done = await _db.AnalysisJobAsync(caseId, ct);
        Assert.Equal((1, JobStatus.Succeeded, 1), ((await _cases.GetAsync(caseId, ct))!.CurrentRevision, done.Status, done.AnalysisRevision));
    }

    [Fact]
    public async Task Every_write_a_job_makes_is_replayable()
    {
        var ct = TestContext.Current.CancellationToken;
        var seen = new System.Collections.Concurrent.ConcurrentBag<(string Call, bool Replayable)>();
        var queue = Record<IJobStore>(_jobs, seen);
        var dispatcher = new JobDispatcher(queue, new BatchOptions(), TimeProvider.System,
            TestCases.AnalysisJob(_db, TestCases.Service(Record<ICaseStore>(_cases, seen), TimeProvider.System)));
        await _cases.QueueCaseAsync("subject-13", "event-13", CaseFiles(), ct);
        seen.Clear();
        await dispatcher.RunOnceAsync(ct);

        Assert.Contains(seen, s => s.Call == nameof(ICaseStore.AcceptAnalysisAsync));
        Assert.All(seen, s => Assert.True(s.Replayable, s.Call));
    }

    private static T Record<T>(T inner, System.Collections.Concurrent.ConcurrentBag<(string, bool)> seen) where T : class
    {
        var proxy = System.Reflection.DispatchProxy.Create<T, Recording<T>>();
        ((Recording<T>)(object)proxy).Attach(inner, seen);
        return proxy;
    }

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
        await _jobs.EnqueueAsync("j1", "T", "k1", "{}", T0, ct);
        var lease = Assert.Single(await _jobs.ClaimAsync("a", 1, new(T0, T0.AddMinutes(1)), ct)).Lease;
        Assert.True(await _jobs.CompleteAsync(lease, 1, T0, ct));
        Assert.False(await _jobs.FailAsync(lease, new("X", DeadLetter: true, T0), T0, ct));
        Assert.Null(await _jobs.ReleaseAsync(lease, new(5, 3), T0, ct));
        Assert.Equal((JobStatus.Succeeded, 1), Assert.Single(await _db.JobsAsync(ct)) is var i ? (i.Status, i.AnalysisRevision) : default);
    }
}
