using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using static Aml.Tests.CloudDocumentWorld;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(CloudDocumentStore), typeof(DocumentWork), typeof(DocumentSweeper))]
public sealed class CloudDocumentOrderTests
{
    public enum Start { NoDocument, PendingTransient, PendingKept, ReadTransient, ReadTransientADayAgo, FailedADayAgo }

    public enum Step { TransientSubmit, KeptSubmit, Sweep, SweepADayOn, TaskRun, Bound, TaskLost }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_document_written_after_the_sweep_ran_its_task_on_nothing_is_read_the_same_day(bool transient)
    {
        using var world = new CloudDocumentWorld();
        async Task MeanwhileAsync()
        {
            world.Clock.Advance(IDocumentTasks.StrandedAfter);
            Assert.Equal(new DocumentSweep(1, 0, 0), await world.Sweeper.SweepAsync(Ct));
            await world.RunQueueAsync(Ct);
            Assert.True(world.Marked);
        }
        world.Cloud.First = ("write documents/", MeanwhileAsync);

        await world.Documents.SubmitAsync([Url], transient, Ct);
        await world.RunQueueAsync(Ct);

        Assert.Equal((DocumentStatus.Read, false), ((await world.StoredAsync(Ct))!.Document.Status, world.Marked));
        Assert.Equal(transient ? 0 : 1, world.Facts.Count);
    }

    [Theory]
    [InlineData(Start.NoDocument, Step.KeptSubmit)]
    [InlineData(Start.NoDocument, Step.TransientSubmit)]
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
    public async Task In_every_order_of_one_and_two_others_no_document_and_no_fact_is_lost(Start start, Step interrupted)
    {
        var places = await ChangesAsync(start, interrupted) + 1;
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
        using var world = new CloudDocumentWorld();
        await StartAsync(world, start);
        var changes = 0;
        world.Cloud.BeforeChange = () => { changes++; return Task.CompletedTask; };
        await RunAsync(world, interrupted);
        return changes;
    }

    private static async Task<string?> BrokenAsync(Start start, Step interrupted, (Step Other, int Place)[] others, int stop)
    {
        using var world = new CloudDocumentWorld();
        await StartAsync(world, start);
        var completed = await InterruptedAsync(world, interrupted, (others, stop));
        var kept = start is Start.FailedADayAgo or Start.PendingKept || others.Any(o => o.Other == Step.KeptSubmit) || (completed && interrupted == Step.KeptSubmit);

        var law = await SettleAsync(world, 2, IDocumentTasks.StrandedAfter) ?? await SettleAsync(world, 3, DocumentReceiver.MaxAge + IDocumentTasks.StrandedAfter)
            ?? (await UnfinishedAsync(world) ? "work is left after days of sweeps" : null) ?? await SettleAsync(world, 1, TimeSpan.FromDays(7));
        if (stop >= 0 && interrupted == Step.TransientSubmit && others[0].Other is Step.SweepADayOn or Step.Bound) world.Cloud.RunLifecycle();
        return law ?? await EndAsync(world, kept);
    }

    private static async Task<bool> InterruptedAsync(CloudDocumentWorld world, Step interrupted, ((Step Other, int Place)[] Others, int Stop) by)
    {
        var place = 0;
        async Task AtAsync(Func<int, bool> here)
        {
            foreach (var (other, _) in by.Others.Where(o => here(o.Place))) await RunAsync(world, other);
        }
        world.Cloud.BeforeChange = async () =>
        {
            var at = place++;
            await AtAsync(p => p == at);
            if (at == by.Stop) throw new InvalidOperationException("stopped");
        };
        var stopped = await Record.ExceptionAsync(() => RunAsync(world, interrupted));
        world.Cloud.BeforeChange = null;
        Assert.True(stopped is null or InvalidOperationException { Message: "stopped" }, stopped?.ToString());
        await AtAsync(p => p >= place);
        return stopped is null;
    }

    private static async Task StartAsync(CloudDocumentWorld world, Start start)
    {
        if (start == Start.NoDocument) return;
        await world.Documents.SubmitAsync([Url], transient: start is not (Start.FailedADayAgo or Start.PendingKept), Ct);
        if (start is Start.PendingTransient or Start.PendingKept) return;
        if (start == Start.FailedADayAgo) await world.Store.FailAsync(CloudStandIn.OrderOf(world.Cloud.Tasks.Values.Single()), "HTTP_STATUS:503", Ct);
        await world.RunQueueAsync(Ct);
        if (start != Start.ReadTransient) world.Clock.Advance(DocumentReceiver.MaxAge);
    }

    private static async Task RunAsync(CloudDocumentWorld world, Step step)
    {
        switch (step)
        {
            case Step.Sweep or Step.SweepADayOn:
                world.Clock.Advance(IDocumentTasks.StrandedAfter + (step == Step.Sweep ? TimeSpan.Zero : DocumentReceiver.MaxAge));
                await world.Sweeper.SweepAsync(Ct);
                break;
            case Step.TaskRun:
                await world.RunQueueAsync(Ct);
                break;
            case Step.Bound:
                world.Clock.Advance(DocumentReceiver.TransientFor);
                await world.Documents.RunBoundAsync(Ct);
                break;
            case Step.TransientSubmit or Step.KeptSubmit:
                await world.Documents.SubmitAsync([Url], transient: step == Step.TransientSubmit, Ct);
                break;
            default:
                world.LoseTasks();
                break;
        }
    }

    private static async Task<string?> SettleAsync(CloudDocumentWorld world, int rounds, TimeSpan apart)
    {
        for (var round = 0; round < rounds; round++)
        {
            world.Clock.Advance(apart);
            await world.Sweeper.SweepAsync(Ct);
            await world.RunQueueAsync(Ct);
        }
        return await UnfinishedAsync(world) && !world.Marked ? "a page has work left and no marker" : null;
    }

    private static async Task<bool> UnfinishedAsync(CloudDocumentWorld world) => await world.StoredAsync(Ct) switch
    {
        null => false,
        { Document.Status: DocumentStatus.Pending } => true,
        { Kept: true, Document: { Status: DocumentStatus.Read, FetchedAt: { } readAt } } => !world.Facts.Contains((Id, readAt)),
        _ => false,
    };

    private static async Task<string?> EndAsync(CloudDocumentWorld world, bool kept)
    {
        var document = await world.StoredAsync(Ct);
        if (world.Marked) return "a marker is left";
        if (world.FactsOfNoKeptDocument > 0) return "facts of a page not kept";
        if (kept && document is not { Kept: true }) return "a kept page is gone";
        return document is { Kept: false } ? "a transient page outlived the bound" : null;
    }
}
