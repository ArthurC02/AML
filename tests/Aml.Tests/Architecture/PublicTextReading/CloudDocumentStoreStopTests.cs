using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.PublicTextReading.Documents;
using static Aml.Tests.CloudDocumentWorld;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(CloudDocumentStore), typeof(DocumentWork))]
public sealed class CloudDocumentStoreStopTests : IDisposable
{
    public enum Step { KeptSubmit, TransientSubmit, KeptAfterRead, SearchedAgain, TaskOfKept, TaskOfTransient, Bound }

    private readonly CloudDocumentWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task BeforeAsync(CloudDocumentWorld world, Step step)
    {
        if (step is Step.KeptSubmit or Step.TransientSubmit) return;
        await world.Documents.SubmitAsync([Url], transient: step != Step.TaskOfKept, Ct);
        if (step is Step.TaskOfKept or Step.TaskOfTransient) return;
        await world.DeliverAsync(Ct);
        world.Clock.Advance(step switch { Step.Bound => DocumentReceiver.TransientFor, Step.SearchedAgain => TimeSpan.FromMinutes(1), _ => TimeSpan.Zero });
    }

    private static Task RunAsync(CloudDocumentWorld world, Step step) => step switch
    {
        Step.KeptSubmit or Step.KeptAfterRead => world.Documents.SubmitAsync([Url], transient: false, Ct),
        Step.TransientSubmit or Step.SearchedAgain => world.Documents.SubmitAsync([Url], transient: true, Ct),
        Step.Bound => world.Documents.RunBoundAsync(Ct),
        _ => world.Work.RunAsync(CloudStandIn.OrderOf(world.Cloud.Tasks.Values.Last()), 0, 3, Ct),
    };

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
        using var whole = new CloudDocumentWorld();
        await BeforeAsync(whole, step);
        var landed = Changes(whole);
        await RunAsync(whole, step);
        Assert.Equal(changes, Changes(whole) - landed);
        await SettleAsync(whole, step);

        for (var n = 0; n < changes; n++) await StoppedAsync(step, n, whole);
    }

    private static int Changes(CloudDocumentWorld world) => world.Cloud.Landed.Count(w => !w.StartsWith("read", StringComparison.Ordinal) && !w.StartsWith("list", StringComparison.Ordinal));

    private static async Task StoppedAsync(Step step, int n, CloudDocumentWorld whole)
    {
        using var world = new CloudDocumentWorld();
        await BeforeAsync(world, step);
        world.Cloud.ChangesLeft = n;
        var stopped = await Record.ExceptionAsync(() => RunAsync(world, step));
        Assert.Equal(step is Step.TaskOfKept or Step.TaskOfTransient, stopped is null);
        world.Cloud.ChangesLeft = null;
        if (step is Step.KeptSubmit or Step.TransientSubmit && await world.Store.GetAsync(Id, Ct) is null) await RunAsync(world, step);
        if (step == Step.SearchedAgain || (step == Step.KeptAfterRead && n < 2)) await RunAsync(world, step);
        await SettleAsync(world, step);

        Assert.Equal(whole.Cloud.State(), world.Cloud.State());
        Assert.Equal(whole.Facts, world.Facts);
        Assert.DoesNotContain(world.Cloud.Names, name => name.StartsWith("pending/", StringComparison.Ordinal));
    }

    private static async Task SettleAsync(CloudDocumentWorld world, Step step)
    {
        if (step == Step.Bound) await RunAsync(world, step);
        await world.Store.SweepAsync(new(world.Clock.GetUtcNow(), DateTimeOffset.MinValue, DateTimeOffset.MinValue), "", Ct);
        await world.DeliverAsync(Ct);
    }

    [Fact]
    public async Task A_write_whose_answer_was_lost_is_known_as_landed()
    {
        await _world.Documents.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Documents.StoredAsync(Id, Ct);
        _world.Cloud.LoseAnswerOf = "write documents/";

        var saving = _world.Store.SaveAsync(queued with { Record = queued.Record with { Status = DocumentStatus.Refused, Problem = "P" } }, Ct);
        _world.Clock.Advance(TimeSpan.FromMilliseconds(200));

        Assert.True(await saving);
        Assert.Equal(3, _world.Cloud.Landed.Count(w => w == $"write documents/{Id}.json"));
        Assert.Equal("P", (await _world.Documents.StoredAsync(Id, Ct)).Record.Problem);
    }

    [Fact]
    public async Task A_document_stranded_without_its_task_is_queued_once_and_only_after_the_grace()
    {
        _world.Cloud.ChangesLeft = 2;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _world.Documents.SubmitAsync([Url], transient: false, Ct));
        _world.Cloud.ChangesLeft = null;

        _world.Clock.Advance(PageFetcher.StrandedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(0, await _world.Documents.Fetcher.QueueStrandedAsync(Ct));
        _world.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(1, await _world.Documents.Fetcher.QueueStrandedAsync(Ct));
        Assert.Equal(0, await _world.Documents.Fetcher.QueueStrandedAsync(Ct));

        await _world.DeliverAsync(Ct);
        Assert.Equal(DocumentStatus.Read, (await _world.Documents.GetAsync(Id, Ct))!.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_a_transient_document_s_object_has_the_time_the_bucket_deletes_it_by(bool read)
    {
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        _world.Clock.Advance(TimeSpan.FromHours(1));
        if (read) await _world.DeliverAsync(Ct);
        Assert.Equal("2026-11-04T00:00:00Z", _world.Cloud.CustomTimeOf($"documents/{Id}.json"));
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        Assert.Equal("2026-11-04T01:00:00Z", _world.Cloud.CustomTimeOf($"documents/{Id}.json"));

        await _world.Documents.SubmitAsync([Url], transient: false, Ct);
        Assert.Null(_world.Cloud.CustomTimeOf($"documents/{Id}.json"));
        await _world.DeliverAsync(Ct);

        Assert.Null(_world.Cloud.CustomTimeOf($"documents/{Id}.json"));
        Assert.Equal(DocumentStatus.Read, (await _world.Documents.GetAsync(Id, Ct))!.Status);
    }

    [Fact]
    public async Task The_bound_reads_only_the_documents_past_it()
    {
        await _world.Documents.SubmitAsync([.. Enumerable.Range(1, 5).Select(i => $"https://news.example.test/many/{i}")], transient: true, Ct);
        _world.Clock.Advance(DocumentReceiver.TransientFor - TimeSpan.FromTicks(1));
        _world.Cloud.Landed.Clear();

        await _world.Documents.RunBoundAsync(Ct);

        Assert.Equal(["list transient/"], _world.Cloud.Landed);
    }
}
