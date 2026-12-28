using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using static Aml.Tests.CloudDocumentWorld;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(CloudDocumentStore), typeof(DocumentWork))]
public sealed class CloudDocumentRaceTests : IDisposable
{
    private readonly CloudDocumentWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_document_kept_while_its_reading_is_being_saved_is_both_kept_and_read()
    {
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        _world.Cloud.First = ("write documents/", () => _world.Documents.SubmitAsync([Url], transient: false, Ct));

        await _world.DeliverAsync(Ct);

        var stored = (await _world.StoredAsync(Ct))!;
        Assert.Equal((DocumentStatus.Read, true), (stored.Document.Status, stored.Kept));
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.Single(_world.Cloud.Tasks);
        Assert.False(_world.Marked);
    }

    [Fact]
    public async Task A_marker_written_since_is_not_deleted_by_the_work_that_ended_before_it()
    {
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        _world.Cloud.First = ("delete pending/", () => _world.Documents.SubmitAsync([Url], transient: false, Ct));
        await _world.Work.RunAsync(CloudStandIn.OrderOf(_world.Cloud.Tasks.Values.Last()), 0, 3, Ct);

        Assert.Empty(_world.Facts);
        Assert.True(_world.Marked);
        Assert.Equal(2, _world.Cloud.Tasks.Count);

        await _world.DeliverAsync(Ct);
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.False(_world.Marked);
    }

    [Fact]
    public async Task A_document_read_after_it_was_given_up_still_gets_its_facts()
    {
        await _world.Documents.SubmitAsync([Url], transient: false, Ct);
        _world.Clock.Advance(DocumentReceiver.MaxAge + TimeSpan.FromTicks(1));
        async Task GivenUpAsync()
        {
            Assert.Equal(new DocumentSweep(0, 1, 0), await _world.Sweeper.SweepAsync(Ct));
            Assert.False(_world.Marked);
        }
        _world.Cloud.First = ("write documents/", GivenUpAsync);

        await _world.RunQueueAsync(Ct);
        Assert.Equal((DocumentStatus.Read, true, 0), ((await _world.StoredAsync(Ct))!.Document.Status, _world.Marked, _world.Facts.Count));

        _world.Clock.Advance(IDocumentTasks.StrandedAfter);
        Assert.Equal(new DocumentSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        await _world.RunQueueAsync(Ct);
        Assert.Equal((1, false), (_world.Facts.Count, _world.Marked));
    }

    [Fact]
    public async Task A_document_read_while_the_sweep_gives_it_up_keeps_its_marker_for_its_facts()
    {
        await _world.Documents.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Documents.StoredAsync(Id, Ct);
        _world.Clock.Advance(DocumentReceiver.MaxAge + TimeSpan.FromTicks(1));
        _world.Cloud.First = ("write documents/", () => _world.Store.SaveAsync(queued with { Record = queued.Record with { Status = DocumentStatus.Read, FetchedAt = T0 } }, Ct));

        Assert.Equal(new DocumentSweep(0, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        Assert.True(_world.Marked);

        Assert.Equal(new DocumentSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        await _world.RunQueueAsync(Ct);
        Assert.Equal([(Id, T0)], _world.Facts);
        Assert.False(_world.Marked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_document_submitted_while_it_is_being_removed_stays(bool transient)
    {
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        await _world.DeliverAsync(Ct);
        _world.Clock.Advance(DocumentReceiver.TransientFor);
        _world.Cloud.First = ("delete documents/", () => _world.Store.SubmittedAsync([Id], transient, _world.Clock.GetUtcNow(), Ct));

        await _world.Documents.RunBoundAsync(Ct);

        Assert.Equal(DocumentStatus.Read, (await _world.Documents.GetAsync(Id, Ct))!.Status);
    }

    [Fact]
    public async Task Two_submits_at_once_make_one_document_and_one_task_and_leave_no_marker()
    {
        _world.Cloud.First = ("write documents/", () => _world.Documents.SubmitAsync([Url], transient: false, Ct));

        var receipt = Assert.Single(await _world.Documents.SubmitAsync([Url], transient: true, Ct));

        Assert.Equal(new DocumentReceipt(Id, Url, DocumentStatus.Pending, T0), receipt);
        Assert.Single(_world.Cloud.Tasks);
        Assert.True((await _world.StoredAsync(Ct))!.Kept);

        await _world.RunQueueAsync(Ct);
        _world.Clock.Advance(IDocumentTasks.StrandedAfter);
        await _world.Sweeper.SweepAsync(Ct);
        await _world.RunQueueAsync(Ct);
        Assert.Equal((DocumentStatus.Read, 1, false), ((await _world.StoredAsync(Ct))!.Document.Status, _world.Facts.Count, _world.Marked));
    }

    [Fact]
    public async Task A_change_that_always_comes_second_is_given_up_after_its_tries()
    {
        await _world.Documents.SubmitAsync([Url], transient: false, Ct);
        var queued = await _world.Documents.StoredAsync(Id, Ct);
        var others = 0;
        async Task OtherAsync()
        {
            others++;
            await _world.Store.SaveAsync(queued with { Record = queued.Record with { Status = DocumentStatus.Failed, Problem = $"P{others}" } }, Ct);
            _world.Cloud.First = ("write documents/", OtherAsync);
        }
        _world.Cloud.First = ("write documents/", OtherAsync);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => _world.Store.SaveAsync(queued with { Record = queued.Record with { Status = DocumentStatus.Failed, Problem = "P" } }, Ct));

        Assert.Equal((CloudDocumentStore.Tries, $"Page {Id} was changed by others at each of 5 tries."), (others, thrown.Message));
    }

    [Fact]
    public async Task A_fetch_begun_for_a_page_removed_since_is_not_saved_over_the_same_day_s_new_request()
    {
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);
        var before = await _world.Documents.StoredAsync(Id, Ct);
        await _world.DeliverAsync(Ct);
        _world.Clock.Advance(DocumentReceiver.TransientFor);
        await _world.Documents.RunBoundAsync(Ct);
        await _world.Documents.SubmitAsync([Url], transient: true, Ct);

        Assert.Equal(before.JobId, (await _world.Documents.StoredAsync(Id, Ct)).JobId);
        Assert.False(await _world.Store.SaveAsync(before with { Record = before.Record with { Status = DocumentStatus.Refused, Problem = "P", FetchedAt = T0 } }, Ct));

        Assert.Equal(DocumentStatus.Pending, (await _world.Documents.GetAsync(Id, Ct))!.Status);
    }
}
