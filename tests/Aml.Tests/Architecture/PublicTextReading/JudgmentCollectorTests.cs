using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Judgments;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Judgments;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>A run of the collection of judgments (external-sources.md#court-judgments-source-1): run twice, stopped half way,
/// out of time, or two at once; when a day is covered, and what is not read of it; and a judgment's work outside its source's hours.</summary>
[Architecture(typeof(JudgmentCollector), typeof(JudgmentSettling), typeof(JudgmentProgressObject), typeof(CloudPageStore), typeof(PageWork))]
public sealed class JudgmentCollectorTests : IDisposable
{
    private readonly JudgmentWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly December(int day) => new(2026, 12, day);

    private static (DateOnly, DateOnly, int)? Covered(int from, int through, int notRead = 0) => (December(from), December(through), notRead);

    private static (DateOnly, DateOnly, int)? Of(JudgmentCoverage? coverage) => coverage is null ? null : (coverage.From, coverage.Through, coverage.NotRead);

    private static string Id(int n) => $"TPDM,115,金訴,{n},20261201,1";

    /// <summary>The judgments given to the store, by part, and what happens at each.</summary>
    private sealed class Parts(IJudgmentPages store, Func<int, Task> each) : IJudgmentPages
    {
        public List<int> Given { get; } = [];

        /// <summary>How many were asked after, by part, and what happens then.</summary>
        public List<int> Asked { get; } = [];

        public Action WhenAsked { get; init; } = () => { };

        public async Task<int> QueueAsync(IReadOnlyList<JudgmentRequest> judgments, DateTimeOffset changedBefore, CancellationToken ct)
        {
            Given.Add(judgments.Count);
            await each(Given.Count);
            return await store.QueueAsync(judgments, changedBefore, ct);
        }

        public Task<IReadOnlyList<JudgmentStanding>> StandingAsync(IReadOnlyList<JudgmentId> judgments, CancellationToken ct)
        {
            Asked.Add(judgments.Count);
            WhenAsked();
            return store.StandingAsync(judgments, ct);
        }
    }

    private void Changed(int day, params string[] ids) => _world.Server.Changed[$"2026-12-{day:00}"] = ids;

    private void Published(params string[] ids)
    {
        foreach (var id in ids) _world.Server.Texts[id] = JudgmentWorld.Text;
    }

    // Civil, no id, and the same id twice; run again within the night, nothing is submitted. What is no id is counted as not read.
    [Fact]
    public async Task The_day_s_judgments_in_scope_are_submitted_once_and_the_day_is_covered_once_they_are_read()
    {
        Changed(9, JudgmentWorld.Second, JudgmentWorld.First, " " + JudgmentWorld.First, "TPDV,115,訴,7,20261201,1", "none");
        Published(JudgmentWorld.First);
        Assert.Null(await _world.Progress.GetAsync(Ct));

        var run = await _world.CollectAsync();

        Assert.Equal([new CollectedDay(December(9), 5, 1, 2, 2, 2, true)], run.Days);
        Assert.Equal((null, 2, null), (run.Coverage, run.Waiting, run.Problem));
        Assert.Null(await _world.Progress.GetAsync(Ct));
        var document = (await _world.DocumentAsync(JudgmentWorld.First))!;
        Assert.Equal((PageStatus.Pending, JudgmentId.Parse(JudgmentWorld.First), true), (document.Status, document.JudgmentId, _world.Marked(JudgmentWorld.First)));
        Assert.Equal(2, _world.Cloud.Tasks.Count);
        Assert.All(_world.Cloud.Tasks, t => Assert.Contains("/queues/judgments/tasks/", t.Key, StringComparison.Ordinal));

        // One read; the other withdrawn, but only once its task has run.
        await _world.RunAsync(JudgmentWorld.First);
        run = await _world.CollectAsync();
        Assert.Equal((0, null, 1), (run.Days.Count, run.Coverage, run.Waiting));
        await _world.RunAsync(JudgmentWorld.Second);
        run = await _world.CollectAsync();
        Assert.Equal((0, Covered(9, 9, notRead: 1), 0), (run.Days.Count, Of(run.Coverage), run.Waiting));
        var kept = (await _world.Progress.GetAsync(Ct))!;
        Assert.Equal((Covered(9, 9, notRead: 1), "M", 0), (Of(kept), Assert.Single(kept.Kinds), kept.Courts.Count));
        Assert.Equal(2, _world.Cloud.Tasks.Count);

        // Counted while its day is covered.
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        _world.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(Covered(12, 12), Of((await _world.CollectAsync()).Coverage));
        Assert.Empty((await _world.Progress.ReadAsync(Ct)).Progress!.Unparsed);
    }

    // Asked again within the night, a day not listed can still come; a later one listed says it had no change.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_day_the_list_lacks_is_covered_once_a_later_day_is_listed(bool late)
    {
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        for (var asked = 0; asked < 2; asked++)
        {
            var lacking = await _world.Collector().CollectAsync(Ct);
            Assert.Equal((0, Covered(9, 9)), (lacking.Days.Count, Of(lacking.Coverage)));
        }
        Assert.Equal([December(10)], (await _world.Progress.ReadAsync(Ct)).Progress!.Unlisted);
        if (late)
        {
            Changed(10, JudgmentWorld.First);
            Assert.Equal([new CollectedDay(December(10), 1, 0, 1, 1, 1, true)], (await _world.CollectAsync()).Days);
            await _world.RunAsync(JudgmentWorld.First);
        }

        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 11), Of((await _world.CollectAsync()).Coverage));
        Assert.Empty((await _world.Progress.ReadAsync(Ct)).Progress!.Unlisted);
    }

    // The later day read first waits for the earlier one, also while the source is closed, when nothing is asked of it.
    [Fact]
    public async Task A_day_is_covered_only_after_the_one_before_it()
    {
        Changed(9, JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Changed(10, JudgmentWorld.Second);
        Published(JudgmentWorld.First, JudgmentWorld.Second);
        await _world.CollectAsync();

        await _world.RunAsync(JudgmentWorld.Second);
        Assert.Equal((null, 1), await SettledAsync());
        await _world.RunAsync(JudgmentWorld.First);
        _world.Clock.Advance(TimeSpan.FromHours(12));
        Assert.Equal((Covered(9, 10), 0), await SettledAsync());

        async Task<((DateOnly, DateOnly, int)?, int)> SettledAsync() => await _world.CollectAsync() is var run ? (Of(run.Coverage), run.Waiting) : default;
    }

    [Fact]
    public async Task The_next_day_extends_what_is_covered_and_a_night_missed_begins_it_again()
    {
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 10), Of((await _world.CollectAsync()).Coverage));
        _world.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(Covered(12, 12), Of((await _world.CollectAsync()).Coverage));

        // Another scope covers nothing of what this one did, and says which it is.
        _world.Clock.Advance(TimeSpan.FromDays(1));
        _world.Server.Changed.Clear();
        Changed(13);
        var civil = new JudgmentCollector(_world.Store, _world.Progress, JudgmentScope.Of(["V"], ["TPD"])!, _world.Clock, _world.Server.Api(_world.Clock));
        var other = (await civil.CollectAsync(Ct)).Coverage!;
        Assert.Equal((Covered(13, 13), "V", "TPD"), (Of(other), Assert.Single(other.Kinds), Assert.Single(other.Courts)));
    }

    // One read, one refused for its text: counted, submitted again a day later, and no more once it is read.
    [Fact]
    public async Task A_judgment_given_up_is_counted_until_a_later_run_has_it_read()
    {
        Changed(9, JudgmentWorld.First, JudgmentWorld.Second);
        Published(JudgmentWorld.First);
        _world.Server.Texts[JudgmentWorld.Second] = " ";
        await _world.CollectAsync();
        await _world.RunAsync(JudgmentWorld.First);
        await _world.RunAsync(JudgmentWorld.Second);
        Assert.Equal("NO_MAIN_TEXT", (await _world.DocumentAsync(JudgmentWorld.Second))!.Problem);

        Assert.Equal(Covered(9, 9, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        Assert.Equal(2, _world.Cloud.Tasks.Count);

        Published(JudgmentWorld.Second);
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        Assert.Equal((PageStatus.Pending, 3), ((await _world.DocumentAsync(JudgmentWorld.Second))!.Status, _world.Cloud.Tasks.Count));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));

        await _world.RunAsync(JudgmentWorld.Second);
        Assert.Equal(Covered(9, 10), Of((await _world.CollectAsync()).Coverage));
    }

    // A source that never answers it ends each time in FAILED.
    [Fact]
    public async Task A_judgment_given_up_is_submitted_again_three_times_a_day_apart_and_stays_counted()
    {
        Changed(9, JudgmentWorld.First);
        _world.Server.Instead = operation => operation == "JDoc" ? new(System.Net.HttpStatusCode.InternalServerError) : null;
        await _world.CollectAsync();
        for (var day = 0; day < 5; day++)
        {
            Assert.Equal(1 + Math.Min(day, JudgmentSettling.MostAgain), _world.Cloud.Tasks.Count);
            await _world.RunAsync(JudgmentWorld.First, PageWork.JudgmentAttempts - 1);
            Assert.Equal(PageStatus.Failed, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
            Assert.Equal(Covered(9, 9 + day, notRead: 1), Of((await _world.CollectAsync()).Coverage));
            _world.Clock.Advance(TimeSpan.FromDays(1));
            await _world.CollectAsync();
        }

        // The run after a night missed begins the coverage again, and nothing is left to try or to count.
        _world.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(Covered(16, 16), Of((await _world.CollectAsync()).Coverage));
        Assert.Empty((await _world.Progress.ReadAsync(Ct)).Progress!.Unread);
    }

    // Read, its facts never taken: no lookup finds its persons, so it holds its day, for eight days and no longer.
    [Fact]
    public async Task A_judgment_that_never_settles_is_given_up_after_eight_days()
    {
        Changed(9, JudgmentWorld.First);
        Published(JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Cloud.ChangesLeft = 1;
        await _world.RunAsync(JudgmentWorld.First);
        _world.Cloud.ChangesLeft = null;
        Assert.Equal(PageStatus.Read, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
        _world.Clock.Advance(JudgmentSettling.WaitedFor - TimeSpan.FromTicks(1));
        Assert.Equal((null, 1), await _world.CollectAsync() is var before ? (before.Coverage, before.Waiting) : default);
        _world.Clock.Advance(TimeSpan.FromTicks(1));
        // Of the days between, no run asked: the coverage is that of the last day.
        Assert.Equal((Covered(17, 17), 0), await _world.CollectAsync() is var after ? (Of(after.Coverage), after.Waiting) : default);
        Assert.Equal(new UnreadJudgment(JudgmentId.Parse(JudgmentWorld.First), December(9), GivenUp: true), Assert.Single((await _world.Progress.ReadAsync(Ct)).Progress!.Unread));
    }

    [Fact]
    public async Task A_run_out_of_time_says_so_covers_nothing_and_the_next_goes_on_from_there()
    {
        Changed(9, [.. Enumerable.Range(1, (2 * JudgmentCollector.PerPart) + 1).Select(Id)]);
        var parts = new Parts(_world.Store, _ => { _world.Clock.Advance(JudgmentCollector.Budget / 2); return Task.CompletedTask; });

        var run = await _world.Collector(parts).CollectAsync(Ct);

        Assert.Equal([new CollectedDay(December(9), 401, 0, 401, 400, 400, false)], run.Days);
        Assert.Equal((JobOutcome.Timeout, null, 400), (run.Problem, run.Coverage, run.Waiting));
        Assert.Empty(parts.Asked);

        run = await _world.Collector(parts).CollectAsync(Ct);
        Assert.Equal([new CollectedDay(December(9), 401, 0, 401, 1, 1, true)], run.Days);
        Assert.Equal((null, null, 401), (run.Problem, run.Coverage, run.Waiting));
        Assert.Equal([200, 200, 1], parts.Given);
        Assert.Equal([200, 200, 1], parts.Asked);
        Assert.Equal(401, _world.Cloud.Tasks.Count);
    }

    // What a run had no time to ask after still waits.
    [Fact]
    public async Task A_run_out_of_time_while_it_asks_what_was_read_covers_nothing_and_the_next_goes_on()
    {
        string[] ids = [.. Enumerable.Range(1, JudgmentCollector.PerPart + 1).Select(Id)];
        Changed(9, ids);
        await _world.CollectAsync();
        foreach (var id in ids) await _world.RunAsync(id);

        var slow = new Parts(_world.Store, _ => Task.CompletedTask) { WhenAsked = () => _world.Clock.Advance(JudgmentCollector.Budget) };
        var run = await _world.Collector(slow).CollectAsync(Ct);
        Assert.Equal((JobOutcome.Timeout, null, 1), (run.Problem, run.Coverage, run.Waiting));

        Assert.Equal(Covered(9, 9), Of((await _world.CollectAsync()).Coverage));
    }

    // At every write of a run the process stops there; the next run leaves the same objects and tasks as one never stopped.
    [Fact]
    public async Task A_run_stopped_anywhere_is_completed_by_the_next()
    {
        using var whole = new JudgmentWorld();
        whole.Server.Changed["2026-12-09"] = [JudgmentWorld.First, JudgmentWorld.Second];
        await whole.CollectAsync();
        var changes = whole.Cloud.Landed.Count(l => l.StartsWith("write", StringComparison.Ordinal) || l == "task");
        Assert.Equal(9, changes);
        for (var stopped = 0; stopped < changes; stopped++)
        {
            using var world = new JudgmentWorld();
            world.Server.Changed["2026-12-09"] = [JudgmentWorld.First, JudgmentWorld.Second];
            world.Cloud.ChangesLeft = stopped;
            await Assert.ThrowsAsync<InvalidOperationException>(world.CollectAsync);
            world.Cloud.ChangesLeft = null;

            Assert.Equal((null, 2), await world.CollectAsync() is var run ? (run.Coverage, run.Waiting) : default);

            Assert.Equal(whole.Cloud.State(), world.Cloud.State());
            Assert.Equal(2, world.Cloud.Tasks.Values.Select(t => CloudStandIn.OrderOf(t).PageId).Distinct().Count());
            await world.RunAsync(JudgmentWorld.First);
            await world.RunAsync(JudgmentWorld.Second);
            Assert.Equal(Covered(9, 9), Of((await world.CollectAsync()).Coverage));
        }
    }

    // Stopped after the try is kept: the judgment is as it was, and the next run submits it.
    [Fact]
    public async Task A_run_stopped_before_it_submits_again_leaves_that_to_the_next()
    {
        Changed(9, JudgmentWorld.First);
        _world.Server.Texts[JudgmentWorld.First] = " ";
        await _world.CollectAsync();
        await _world.RunAsync(JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        var stops = new Parts(_world.Store, _ => throw new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _world.Collector(stops).CollectAsync(Ct));

        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        Assert.Equal((PageStatus.Pending, 2), ((await _world.DocumentAsync(JudgmentWorld.First))!.Status, Assert.Single((await _world.Progress.ReadAsync(Ct)).Progress!.Unread).Again));
    }

    [Fact]
    public async Task Of_two_runs_at_once_one_leaves_the_rest_to_the_other()
    {
        Changed(9, JudgmentWorld.First);
        var first = new Parts(_world.Store, _ => _world.CollectAsync());

        var run = await _world.Collector(first).CollectAsync(Ct);

        Assert.Equal((false, null, 1, null), (Assert.Single(run.Days).Completed, run.Coverage, run.Waiting, run.Problem));
        Assert.Single(_world.Cloud.Tasks);
    }

    [Fact]
    public async Task Outside_the_hours_nothing_is_asked_and_the_run_says_why()
    {
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromHours(12));
        _world.Server.Asked.Clear();
        var closed = await _world.CollectAsync();
        Assert.Equal(("JUDGMENT_SOURCE_CLOSED", Covered(9, 9)), (closed.Problem, Of(closed.Coverage)));
        Assert.Empty(_world.Server.Asked);
    }

    // The queue spends most of a judgment's attempts by day. Its last one there stores nothing, and the sweep makes the task again
    // until the week is over.
    [Fact]
    public async Task A_judgment_waits_a_week_for_its_source_s_hours_and_then_fails()
    {
        Changed(9, JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromHours(12));

        Assert.Equal(new JobOutcome.Retry("JUDGMENT_SOURCE_CLOSED"), await _world.RunAsync(JudgmentWorld.First, PageWork.JudgmentAttempts - 1));
        Assert.Equal(PageStatus.Pending, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
        _world.Clock.Advance(TimeSpan.FromHours(13));
        Assert.Equal(new PageSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        Assert.Equal(PageStatus.Pending, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);

        _world.Clock.Advance(CloudPageStore.AbandonedAfter);
        Assert.Equal(new PageSweep(0, 1, 0), await _world.Sweeper.SweepAsync(Ct));
        var failed = (await _world.DocumentAsync(JudgmentWorld.First))!;
        Assert.Equal((PageStatus.Failed, JudgmentId.Parse(JudgmentWorld.First), false), (failed.Status, failed.JudgmentId, _world.Marked(JudgmentWorld.First)));
        Assert.True(JudgmentSettling.WaitedFor > PageReceiver.MaxAge + CloudPageStore.AbandonedAfter);
    }
}
