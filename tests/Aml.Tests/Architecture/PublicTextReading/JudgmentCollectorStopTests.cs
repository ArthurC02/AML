using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Judgments;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(JudgmentCollector), typeof(CloudDocumentStore))]
public sealed class JudgmentCollectorStopTests : JudgmentCollectorTestBase
{
    private static string Id(int n) => $"TPDM,115,金訴,{n},20261201,1";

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
            Assert.Equal(2, world.Cloud.Tasks.Values.Select(t => CloudStandIn.OrderOf(t).DocumentId).Distinct().Count());
            await world.RunAsync(JudgmentWorld.First);
            await world.RunAsync(JudgmentWorld.Second);
            Assert.Equal(Covered(9, 9), Of((await world.CollectAsync()).Coverage));
        }
    }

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
        Assert.Equal((DocumentStatus.Pending, 2), ((await _world.DocumentAsync(JudgmentWorld.First))!.Status, Assert.Single((await _world.Progress.ReadAsync(Ct)).Progress!.Unread).Again));
    }
}
