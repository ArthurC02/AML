using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using static Aml.Tests.CloudPageWorld;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// A submit, a task's run or a sweep whose process stands still between any two of its changes (cloud-platform.md#state) while
/// the others go on: the sweep, a task's run, the transient bound, another search's or a kept submit of the same URL, a task lost. Whatever
/// the order, no page is left without the marker by which its work is found, and after the sweeps and task runs of some days
/// nothing is left to do.
/// </summary>
[Architecture(typeof(CloudPageStore), typeof(PageWork), typeof(PageSweeper))]
public sealed class CloudPageOrderTests
{
    public enum Start { NoPage, PendingTransient, PendingKept, ReadTransient, ReadTransientADayAgo, FailedADayAgo }

    public enum Step { TransientSubmit, KeptSubmit, Sweep, SweepADayOn, TaskRun, Bound, TaskLost }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Marker written; the page's write stands still past the grace; the sweep makes the task, which runs and finds no page; then
    // the page is written, and its own task's name is taken.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_written_after_the_sweep_ran_its_task_on_nothing_is_read_the_same_day(bool transient)
    {
        using var world = new CloudPageWorld();
        async Task MeanwhileAsync()
        {
            world.Clock.Advance(IPageTasks.StrandedAfter);
            Assert.Equal(new PageSweep(1, 0, 0), await world.Sweeper.SweepAsync(Ct));
            await world.RunQueueAsync(Ct);
            Assert.True(world.Marked);
        }
        world.Cloud.First = ("write pages/", MeanwhileAsync);

        await world.Pages.SubmitAsync([Url], transient, Ct);
        await world.RunQueueAsync(Ct);

        Assert.Equal((PageStatus.Read, false), ((await world.StoredAsync(Ct))!.Page.Status, world.Marked));
        Assert.Equal(transient ? 0 : 1, world.Facts.Count);
    }

    // Every pair of the others at every two places of the interrupted one; and every one of them, the interrupted process stopping
    // at each of its changes instead of going on. From the starts of a day ago the stops alone: their pairs take longest and find
    // no fault the others miss.
    [Theory]
    [InlineData(Start.NoPage, Step.KeptSubmit)]
    [InlineData(Start.NoPage, Step.TransientSubmit)]
    [InlineData(Start.PendingTransient, Step.KeptSubmit)]
    [InlineData(Start.PendingTransient, Step.TransientSubmit)]
    [InlineData(Start.PendingTransient, Step.TaskRun)]
    [InlineData(Start.PendingTransient, Step.SweepADayOn)]
    [InlineData(Start.PendingKept, Step.TaskRun)]
    [InlineData(Start.PendingKept, Step.SweepADayOn)]
    [InlineData(Start.ReadTransient, Step.KeptSubmit)]
    [InlineData(Start.ReadTransient, Step.TransientSubmit)]
    [InlineData(Start.ReadTransientADayAgo, Step.KeptSubmit)]
    [InlineData(Start.ReadTransientADayAgo, Step.TransientSubmit)]
    [InlineData(Start.FailedADayAgo, Step.KeptSubmit)]
    [InlineData(Start.FailedADayAgo, Step.TransientSubmit)]
    public async Task In_every_order_of_one_and_two_others_no_page_and_no_fact_is_lost(Start start, Step interrupted)
    {
        var places = await ChangesAsync(start, interrupted) + 1; // before each of its changes, and after them all
        var others = (from other in Enum.GetValues<Step>() from place in Enumerable.Range(0, places) select (other, place)).ToList();
        var pairs = from a in others from b in others where a.place <= b.place && start is not (Start.ReadTransientADayAgo or Start.FailedADayAgo) select (a, b, stop: -1);
        var stops = from a in others from stop in Enumerable.Range(a.place, places - a.place) select (a, b: a, stop);
        var broken = new List<string>();
        foreach (var (a, b, stop) in pairs.Concat(stops))
            if (await BrokenAsync(start, interrupted, stop < 0 ? [a, b] : [a], stop) is { } law) broken.Add($"{a} {b} stop {stop}: {law}");

        Assert.Empty(broken);
    }

    private static async Task<int> ChangesAsync(Start start, Step interrupted)
    {
        using var world = new CloudPageWorld();
        await StartAsync(world, start);
        var changes = 0;
        world.Cloud.BeforeChange = () => { changes++; return Task.CompletedTask; };
        await RunAsync(world, interrupted);
        return changes;
    }

    private static async Task<string?> BrokenAsync(Start start, Step interrupted, (Step Other, int Place)[] others, int stop)
    {
        using var world = new CloudPageWorld();
        await StartAsync(world, start);
        var kept = start is Start.FailedADayAgo or Start.PendingKept;
        var place = 0;
        async Task AtAsync(Func<int, bool> here)
        {
            foreach (var (other, _) in others.Where(o => here(o.Place)))
            {
                await RunAsync(world, other);
                kept |= other == Step.KeptSubmit;
            }
        }
        world.Cloud.BeforeChange = async () =>
        {
            var at = place++;
            await AtAsync(p => p == at);
            if (at == stop) throw new InvalidOperationException("stopped");
        };
        var stopped = await Record.ExceptionAsync(() => RunAsync(world, interrupted));
        world.Cloud.BeforeChange = null;
        Assert.True(stopped is null or InvalidOperationException { Message: "stopped" }, stopped?.ToString());
        kept |= stopped is null && interrupted == Step.KeptSubmit;
        await AtAsync(p => p >= place);

        var law = await SettleAsync(world, 2, IPageTasks.StrandedAfter) ?? await SettleAsync(world, 3, PageReceiver.MaxAge + IPageTasks.StrandedAfter)
            ?? (await UnfinishedAsync(world) ? "work is left after days of sweeps" : null) ?? await SettleAsync(world, 1, TimeSpan.FromDays(7));
        // Only a transient page whose own submit stood still for a day and then stopped may need the bucket's rule: any other goes by the bound.
        if (stop >= 0 && interrupted == Step.TransientSubmit && others[0].Other is Step.SweepADayOn or Step.Bound) world.Cloud.RunLifecycle();
        return law ?? await EndAsync(world, kept);
    }

    private static async Task StartAsync(CloudPageWorld world, Start start)
    {
        if (start == Start.NoPage) return;
        await world.Pages.SubmitAsync([Url], transient: start is not (Start.FailedADayAgo or Start.PendingKept), Ct);
        if (start is Start.PendingTransient or Start.PendingKept) return;
        if (start == Start.FailedADayAgo) await world.Store.FailAsync(CloudStandIn.OrderOf(world.Cloud.Tasks.Values.Single()), "HTTP_STATUS:503", Ct);
        await world.RunQueueAsync(Ct);
        if (start != Start.ReadTransient) world.Clock.Advance(PageReceiver.MaxAge);
    }

    private static async Task RunAsync(CloudPageWorld world, Step step)
    {
        switch (step)
        {
            case Step.Sweep or Step.SweepADayOn:
                world.Clock.Advance(IPageTasks.StrandedAfter + (step == Step.Sweep ? TimeSpan.Zero : PageReceiver.MaxAge));
                await world.Sweeper.SweepAsync(Ct);
                break;
            case Step.TaskRun:
                await world.RunQueueAsync(Ct);
                break;
            case Step.Bound:
                world.Clock.Advance(PageReceiver.TransientFor);
                await world.Pages.RunBoundAsync(Ct);
                break;
            case Step.TransientSubmit or Step.KeptSubmit:
                await world.Pages.SubmitAsync([Url], transient: step == Step.TransientSubmit, Ct);
                break;
            default:
                world.LoseTasks();
                break;
        }
    }

    /// <summary>The law after every round: what a page still needs is found by its marker.</summary>
    private static async Task<string?> SettleAsync(CloudPageWorld world, int rounds, TimeSpan apart)
    {
        for (var round = 0; round < rounds; round++)
        {
            world.Clock.Advance(apart);
            await world.Sweeper.SweepAsync(Ct);
            await world.RunQueueAsync(Ct);
        }
        return await UnfinishedAsync(world) && !world.Marked ? "a page has work left and no marker" : null;
    }

    private static async Task<bool> UnfinishedAsync(CloudPageWorld world) => await world.StoredAsync(Ct) switch
    {
        null => false,
        { Page.Status: PageStatus.Pending } => true,
        { Kept: true, Page: { Status: PageStatus.Read, FetchedAt: { } readAt } } => !world.Facts.Contains((Id, readAt)),
        _ => false,
    };

    private static async Task<string?> EndAsync(CloudPageWorld world, bool kept)
    {
        var page = await world.StoredAsync(Ct);
        return world.Marked ? "a marker is left"
            : world.FactsOfNoKeptPage > 0 ? "facts of a page not kept"
            : kept && page is not { Kept: true } ? "a kept page is gone"
            : page is { Kept: false } ? "a transient page outlived the bound"
            : null;
    }
}
