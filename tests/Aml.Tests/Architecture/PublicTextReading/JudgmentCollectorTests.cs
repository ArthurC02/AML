using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Judgments;
using Aml.Services.PublicTextReading.Judgments;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(JudgmentCollector), typeof(JudgmentProgressObject))]
public sealed class JudgmentCollectorTests : JudgmentCollectorTestBase
{
    [Fact]
    public async Task The_day_s_judgments_in_scope_are_submitted_once_and_the_day_is_covered_once_they_are_read()
    {
        Changed(9, JudgmentWorld.Second, JudgmentWorld.First, " " + JudgmentWorld.First, "TPDV,115,訴,7,20261201,1", "none");
        Published(JudgmentWorld.First);
        Assert.Null((await _world.Progress.ReadAsync(Ct)).Progress?.Covered);

        await SubmittedAsync();

        await _world.RunAsync(JudgmentWorld.First);
        var run = await _world.CollectAsync();
        Assert.Equal((0, null, 1), (run.Days.Count, run.Coverage, run.Waiting));
        await _world.RunAsync(JudgmentWorld.Second);
        run = await _world.CollectAsync();
        Assert.Equal((0, Covered(9, 9, notRead: 1), 0), (run.Days.Count, Of(run.Coverage), run.Waiting));
        var kept = (await _world.Progress.ReadAsync(Ct)).Progress!.Covered!;
        Assert.Equal((Covered(9, 9, notRead: 1), "M", 0), (Of(kept), Assert.Single(kept.Kinds), kept.Courts.Count));
        Assert.Equal(2, _world.Cloud.Tasks.Count);

        await CoveredOnAsync();
    }

    private async Task SubmittedAsync()
    {
        var run = await _world.CollectAsync();

        Assert.Equal([new CollectedDay(December(9), 5, 1, 2, 2, 2, true)], run.Days);
        Assert.Equal((null, 2, null), (run.Coverage, run.Waiting, run.Problem));
        Assert.Null((await _world.Progress.ReadAsync(Ct)).Progress?.Covered);
        var document = (await _world.DocumentAsync(JudgmentWorld.First))!;
        Assert.Equal((DocumentStatus.Pending, JudgmentId.Parse(JudgmentWorld.First), true), (document.Status, document.JudgmentId, _world.Marked(JudgmentWorld.First)));
        Assert.Equal(2, _world.Cloud.Tasks.Count);
        Assert.All(_world.Cloud.Tasks, t => Assert.Contains("/queues/judgments/tasks/", t.Key, StringComparison.Ordinal));
    }

    private async Task CoveredOnAsync()
    {
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        _world.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(Covered(12, 12), Of((await _world.CollectAsync()).Coverage));
        Assert.Empty((await _world.Progress.ReadAsync(Ct)).Progress!.Unparsed);
    }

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

        _world.Clock.Advance(TimeSpan.FromDays(1));
        _world.Server.Changed.Clear();
        Changed(13);
        var civil = new JudgmentCollector(_world.Store, _world.Progress, JudgmentScope.Of(["V"], ["TPD"])!, _world.Clock, _world.Server.Api(_world.Clock));
        var other = (await civil.CollectAsync(Ct)).Coverage!;
        Assert.Equal((Covered(13, 13), "V", "TPD"), (Of(other), Assert.Single(other.Kinds), Assert.Single(other.Courts)));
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
}
