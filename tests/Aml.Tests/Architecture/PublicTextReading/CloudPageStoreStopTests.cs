using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using static Aml.Tests.CloudPageWorld;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The bucket's page store (cloud-platform.md#state) when the process stops between any two of its changes, when a change's
/// answer is lost, and when two writers meet on one page.
/// </summary>
[Architecture(typeof(CloudPageStore), typeof(PageWork))]
public sealed class CloudPageStoreStopTests : IDisposable
{
    public enum Step { KeptSubmit, TransientSubmit, KeptAfterRead, SearchedAgain, TaskOfKept, TaskOfTransient, Bound }

    private readonly CloudPageWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task BeforeAsync(CloudPageWorld world, Step step)
    {
        if (step is Step.KeptSubmit or Step.TransientSubmit) return;
        await world.Pages.SubmitAsync([Url], transient: step != Step.TaskOfKept, Ct);
        if (step is Step.TaskOfKept or Step.TaskOfTransient) return;
        await world.DeliverAsync(Ct);
        world.Clock.Advance(step == Step.Bound ? PageReceiver.TransientFor : step == Step.SearchedAgain ? TimeSpan.FromMinutes(1) : TimeSpan.Zero);
    }

    private static Task RunAsync(CloudPageWorld world, Step step) => step switch
    {
        Step.KeptSubmit or Step.KeptAfterRead => world.Pages.SubmitAsync([Url], transient: false, Ct),
        Step.TransientSubmit or Step.SearchedAgain => world.Pages.SubmitAsync([Url], transient: true, Ct),
        Step.Bound => world.Pages.RunBoundAsync(Ct),
        _ => world.Work.RunAsync(CloudStandIn.OrderOf(world.Cloud.Tasks.Values.Last()), 0, 3, Ct),
    };

    // The process stopped before its n-th change, for every n; then nobody submits again: the sweep and the queue alone (for a
    // removal, which has no task, the next removal) bring what an uninterrupted run leaves. No marker is left behind.
    [Theory]
    [InlineData(Step.KeptSubmit, 3)]
    [InlineData(Step.TransientSubmit, 4)]
    [InlineData(Step.KeptAfterRead, 3)]
    [InlineData(Step.SearchedAgain, 2)]
    [InlineData(Step.TaskOfKept, 3)]
    [InlineData(Step.TaskOfTransient, 2)]
    [InlineData(Step.Bound, 2)]
    public async Task A_stop_before_any_change_is_completed_without_the_caller(Step step, int changes)
    {
        using var whole = new CloudPageWorld();
        await BeforeAsync(whole, step);
        var landed = Changes(whole);
        await RunAsync(whole, step);
        Assert.Equal(changes, Changes(whole) - landed);
        await SettleAsync(whole, step);

        for (var n = 0; n < changes; n++) await StoppedAsync(step, n, whole);
    }

    private static int Changes(CloudPageWorld world) => world.Cloud.Landed.Count(w => !w.StartsWith("read", StringComparison.Ordinal) && !w.StartsWith("list", StringComparison.Ordinal));

    private static async Task StoppedAsync(Step step, int n, CloudPageWorld whole)
    {
        using var world = new CloudPageWorld();
        await BeforeAsync(world, step);
        world.Cloud.ChangesLeft = n;
        // A task's attempt answers its failure; every other caller sees it.
        var stopped = await Record.ExceptionAsync(() => RunAsync(world, step));
        Assert.Equal(step is Step.TaskOfKept or Step.TaskOfTransient, stopped is null);
        world.Cloud.ChangesLeft = null;
        // A submit stopped before its page was written leaves no page: its caller, answered with an error, asks again.
        if (step is Step.KeptSubmit or Step.TransientSubmit && await world.Store.GetAsync(Id, Ct) is null) await RunAsync(world, step);
        if (step == Step.SearchedAgain || (step == Step.KeptAfterRead && n < 2)) await RunAsync(world, step);
        await SettleAsync(world, step);

        Assert.Equal(whole.Cloud.State(), world.Cloud.State());
        Assert.Equal(whole.Facts, world.Facts);
        Assert.DoesNotContain(world.Cloud.Names, name => name.StartsWith("pending/", StringComparison.Ordinal));
    }

    private static async Task SettleAsync(CloudPageWorld world, Step step)
    {
        if (step == Step.Bound) await RunAsync(world, step);
        // The clock stands for the reading's times to agree between the runs, so the grace is given instead of waited for.
        await world.Store.SweepAsync(world.Clock.GetUtcNow(), DateTimeOffset.MinValue, DateTimeOffset.MinValue, "", Ct);
        await world.DeliverAsync(Ct);
    }

    // The write of the page landed, its answer did not: sent again it is refused by itself, and is still this caller's write.
    [Fact]
    public async Task A_write_whose_answer_was_lost_is_known_as_landed()
    {
        await _world.Pages.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Pages.StoredAsync(Id, Ct);
        _world.Cloud.LoseAnswerOf = "write pages/";

        var saving = _world.Store.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Refused, Problem = "P" } }, Ct);
        _world.Clock.Advance(TimeSpan.FromMilliseconds(200)); // the wait before the second sending

        Assert.True(await saving);
        Assert.Equal(3, _world.Cloud.Landed.Count(w => w == $"write pages/{Id}.json")); // the submit's, and the save's two
        Assert.Equal("P", (await _world.Pages.StoredAsync(Id, Ct)).Page.Problem);
    }

    // Another writer's change lands before the write is sent: refused by the other's, so made again on it. Kept while PENDING is
    // no new work: the marker and the task are the first submit's.
    [Fact]
    public async Task A_page_kept_while_its_reading_is_being_saved_is_both_kept_and_read()
    {
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        _world.Cloud.First = ("write pages/", () => _world.Pages.SubmitAsync([Url], transient: false, Ct));

        await _world.DeliverAsync(Ct);

        var stored = (await _world.StoredAsync(Ct))!;
        Assert.Equal((PageStatus.Read, true), (stored.Page.Status, stored.Kept));
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.Single(_world.Cloud.Tasks);
        Assert.False(_world.Marked);
    }

    // The page made kept between the task's last look and its deletion of the marker: the marker the keep wrote is another, so it
    // stays, and with it the facts still owed.
    [Fact]
    public async Task A_marker_written_since_is_not_deleted_by_the_work_that_ended_before_it()
    {
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        _world.Cloud.First = ("delete pending/", () => _world.Pages.SubmitAsync([Url], transient: false, Ct));
        await RunAsync(_world, Step.TaskOfTransient);

        Assert.Empty(_world.Facts);
        Assert.True(_world.Marked);
        Assert.Equal(2, _world.Cloud.Tasks.Count); // the fetch, and the facts of the page made kept

        await _world.DeliverAsync(Ct);
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.False(_world.Marked);
    }

    // A task the queue began only after a day is still fetching when the sweep gives its page up, FAILED, and deletes its marker:
    // its READ is new work under a new marker, by which the next sweep finds the facts still owed.
    [Fact]
    public async Task A_page_read_after_it_was_given_up_still_gets_its_facts()
    {
        await _world.Pages.SubmitAsync([Url], transient: false, Ct);
        _world.Clock.Advance(PageReceiver.MaxAge + TimeSpan.FromTicks(1));
        async Task GivenUpAsync()
        {
            Assert.Equal(new PageSweep(0, 1, 0), await _world.Sweeper.SweepAsync(Ct));
            Assert.False(_world.Marked);
        }
        _world.Cloud.First = ("write pages/", GivenUpAsync);

        await _world.RunQueueAsync(Ct);
        Assert.Equal((PageStatus.Read, true, 0), ((await _world.StoredAsync(Ct))!.Page.Status, _world.Marked, _world.Facts.Count));

        _world.Clock.Advance(IPageTasks.StrandedAfter);
        Assert.Equal(new PageSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        await _world.RunQueueAsync(Ct);
        Assert.Equal((1, false), (_world.Facts.Count, _world.Marked));
    }

    // The other way round: the page is saved READ, and the task stops there, while the sweep is giving it up. Nothing is failed,
    // and the marker, still the page's, stays for the facts.
    [Fact]
    public async Task A_page_read_while_the_sweep_gives_it_up_keeps_its_marker_for_its_facts()
    {
        await _world.Pages.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Pages.StoredAsync(Id, Ct);
        _world.Clock.Advance(PageReceiver.MaxAge + TimeSpan.FromTicks(1));
        _world.Cloud.First = ("write pages/", () => _world.Store.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Read, FetchedAt = T0 } }, Ct));

        Assert.Equal(new PageSweep(0, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        Assert.True(_world.Marked);

        Assert.Equal(new PageSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        await _world.RunQueueAsync(Ct);
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.False(_world.Marked);
    }

    // Kept, or searched for again, between the removal's read and its delete: the delete is refused, and the page, read again, stays.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_submitted_while_it_is_being_removed_stays(bool transient)
    {
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        await _world.DeliverAsync(Ct);
        _world.Clock.Advance(PageReceiver.TransientFor);
        // The store's own part of a submit: a whole one would run the bound itself first.
        _world.Cloud.First = ("delete pages/", () => _world.Store.SubmittedAsync([Id], transient, _world.Clock.GetUtcNow(), DateTimeOffset.MinValue, Ct));

        await _world.Pages.RunBoundAsync(Ct);

        Assert.Equal(PageStatus.Read, (await _world.Pages.GetAsync(Id, Ct))!.Status);
    }

    // The second submit's marker is written over the first's: it names no page's work, so its task, made by the sweep, ends it.
    [Fact]
    public async Task Two_submits_at_once_make_one_page_and_one_task_and_leave_no_marker()
    {
        _world.Cloud.First = ("write pages/", () => _world.Pages.SubmitAsync([Url], transient: false, Ct));

        var receipt = Assert.Single(await _world.Pages.SubmitAsync([Url], transient: true, Ct));

        Assert.Equal(new PageReceipt(Id, Url, PageStatus.Pending, T0), receipt);
        Assert.Single(_world.Cloud.Tasks);
        Assert.True((await _world.StoredAsync(Ct))!.Kept);

        await _world.RunQueueAsync(Ct);
        _world.Clock.Advance(IPageTasks.StrandedAfter);
        await _world.Sweeper.SweepAsync(Ct);
        await _world.RunQueueAsync(Ct);
        Assert.Equal((PageStatus.Read, 1, false), ((await _world.StoredAsync(Ct))!.Page.Status, _world.Facts.Count, _world.Marked));
    }

    // Another writer first at every try: the change is given up after the bound, naming the page's id and no URL.
    [Fact]
    public async Task A_change_that_always_comes_second_is_given_up_after_its_tries()
    {
        await _world.Pages.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Pages.StoredAsync(Id, Ct);
        var others = 0;
        async Task OtherAsync()
        {
            others++;
            await _world.Store.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Failed, Problem = $"P{others}" } }, Ct);
            _world.Cloud.First = ("write pages/", OtherAsync);
        }
        _world.Cloud.First = ("write pages/", OtherAsync);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => _world.Store.SaveAsync(queued with { Page = queued.Page with { Status = PageStatus.Failed, Problem = "P" } }, Ct));

        Assert.Equal((CloudPageStore.Tries, $"Page {Id} was changed by others at each of 5 tries."), (others, thrown.Message));
    }

    // A delivery still fetching while the page is read, removed and requested again the same day, under the same job: its older
    // fetch is not the new request's, which stays to be read.
    [Fact]
    public async Task A_fetch_begun_for_a_page_removed_since_is_not_saved_over_the_same_day_s_new_request()
    {
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        var before = await _world.Pages.StoredAsync(Id, Ct);
        await _world.DeliverAsync(Ct);
        _world.Clock.Advance(PageReceiver.TransientFor);
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);

        Assert.Equal(before.JobId, (await _world.Pages.StoredAsync(Id, Ct)).JobId);
        Assert.False(await _world.Store.SaveAsync(before with { Page = before.Page with { Status = PageStatus.Refused, Problem = "P", FetchedAt = T0 } }, Ct));

        Assert.Equal(PageStatus.Pending, (await _world.Pages.GetAsync(Id, Ct))!.Status);
    }

    // The bucket's lifecycle rule deletes an object some days after its custom time and never one without: every write of a
    // transient page names its latest request's time, and the page made kept, PENDING or read, is a new object without it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_a_transient_page_s_object_has_the_time_the_bucket_deletes_it_by(bool read)
    {
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        _world.Clock.Advance(TimeSpan.FromHours(1));
        if (read) await _world.DeliverAsync(Ct);
        Assert.Equal("2026-11-04T00:00:00Z", _world.Cloud.CustomTimeOf($"pages/{Id}.json"));
        await _world.Pages.SubmitAsync([Url], transient: true, Ct);
        Assert.Equal("2026-11-04T01:00:00Z", _world.Cloud.CustomTimeOf($"pages/{Id}.json"));

        await _world.Pages.SubmitAsync([Url], transient: false, Ct);
        Assert.Null(_world.Cloud.CustomTimeOf($"pages/{Id}.json"));
        await _world.DeliverAsync(Ct);

        Assert.Null(_world.Cloud.CustomTimeOf($"pages/{Id}.json"));
        Assert.Equal(PageStatus.Read, (await _world.Pages.GetAsync(Id, Ct))!.Status);
    }

    // The bound's cost: one listing a submit, which reads no page still inside the bound.
    [Fact]
    public async Task The_bound_reads_only_the_pages_past_it()
    {
        await _world.Pages.SubmitAsync([.. Enumerable.Range(1, 5).Select(i => $"https://news.example.test/many/{i}")], transient: true, Ct);
        _world.Clock.Advance(PageReceiver.TransientFor - TimeSpan.FromTicks(1));
        _world.Cloud.Landed.Clear();

        await _world.Pages.RunBoundAsync(Ct);

        Assert.Equal(["list transient/"], _world.Cloud.Landed);
    }

    // The port's repair (IPageStore.QueueStrandedAsync): a page stopped before its task gets one after the grace, once.
    [Fact]
    public async Task A_page_stranded_without_its_task_is_queued_once_and_only_after_the_grace()
    {
        _world.Cloud.ChangesLeft = 2; // the marker and the page
        await Assert.ThrowsAsync<InvalidOperationException>(() => _world.Pages.SubmitAsync([Url], transient: false, Ct));
        _world.Cloud.ChangesLeft = null;

        _world.Clock.Advance(PageFetcher.StrandedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(0, await _world.Pages.Fetcher.QueueStrandedAsync(Ct));
        _world.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, await _world.Pages.Fetcher.QueueStrandedAsync(Ct));
        Assert.Equal(0, await _world.Pages.Fetcher.QueueStrandedAsync(Ct));

        await _world.DeliverAsync(Ct);
        Assert.Equal(PageStatus.Read, (await _world.Pages.GetAsync(Id, Ct))!.Status);
    }
}
