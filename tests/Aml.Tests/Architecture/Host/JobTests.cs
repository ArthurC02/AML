using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(JobDispatcher), typeof(JobOutcomeRecorder), typeof(JobStore))]
public sealed class JobTests : ServiceTestBase
{
    private sealed class OutcomeBroken(bool outcomeThrows) : IJobHandler
    {
        public string JobType => "TEST_OUTCOME_BROKEN";

        public Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct) => throw new InvalidOperationException("attempt failed");

        public JobOutcome? Outcome(Exception e) => outcomeThrows ? throw new FormatException("mapping bug") : new JobOutcome.Done();
    }

    [Theory]
    [InlineData(true, "threw FormatException")]
    [InlineData(false, "called InvalidOperationException done")]
    public async Task A_handler_outcome_that_throws_or_calls_a_failure_done_records_the_attempt_fault(bool outcomeThrows, string warning)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "TEST_OUTCOME_BROKEN", "b1", "k1", "{}", T0, ct);
        var warnings = new List<string>();
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2 }, TimeProvider.System, new OutcomeBroken(outcomeThrows)) { Warn = warnings.Add };

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.Pending, "EXCEPTION:InvalidOperationException", 1), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Contains(warning, Assert.Single(warnings), StringComparison.Ordinal);
    }

    private sealed class Slow(ManualTimeProvider clock, TimeSpan takes) : IStageReader
    {
        public string Name => "llm";

        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            clock.Advance(takes);
            return new(LegalStage.Unknown);
        }
    }

    [Theory]
    [InlineData(1, JobStatus.Succeeded, null, 1)]
    [InlineData(3, JobStatus.Pending, JobOutcome.Timeout, 0)]
    public async Task The_deadline_runs_on_the_injected_clock(int minutes, JobStatus status, string? error, long analyses)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var service = TestCases.Service(_cases, clock, new Slow(clock, TimeSpan.FromMinutes(minutes)));
        var batch = new BatchService(_jobs, clock);
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-15", "event-15", CaseFiles())], ct);
        await new JobDispatcher(_jobs, new BatchOptions(), clock, new CaseAnalysisJob(service, new TxtCaseReader())).RunOnceAsync(ct);

        var item = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((status, error), (item.Status, item.ErrorCode));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(analyses, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
    }

    [Fact]
    public async Task A_claimed_job_s_wait_is_counted_from_when_it_was_due()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("w", 1, new(T0, T0.AddMinutes(5)), ct));
        Assert.True(await _jobs.FailAsync(new(new("j1"), "w"), new("ANALYSIS_FAILED", DeadLetter: false, T0.AddMinutes(10)), T0, ct));
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0, ct);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), new ManualTimeProvider(T0.AddMinutes(15)), new CaseAnalysisJob(_caseService, new TxtCaseReader()));
        using var waits = new FlowMeasurements("aml.job.wait");

        Assert.Equal(2, await dispatcher.RunOnceAsync(ct));

        Assert.Equal([300L, 900L], waits.Seen.Select(m => m.Value).Order());
    }
}
