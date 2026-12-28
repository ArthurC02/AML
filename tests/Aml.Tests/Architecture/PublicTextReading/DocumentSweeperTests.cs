using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentSweeper))]
public sealed class DocumentSweeperTests : DocumentWorkTestBase
{
    [Fact]
    public async Task The_sweep_makes_a_missing_task_after_the_grace_from_its_listing_alone_and_fails_a_document_pending_over_a_day()
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        await SubmittedAsync();
        _cloud.Tasks.Clear();
        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.Equal(new DocumentSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        _cloud.Landed.Clear();
        Assert.Equal(new DocumentSweep(1, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(new DocumentSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(["list transient/", "list pending/", "task", "list transient/", "list pending/", "task"], _cloud.Landed);

        _clock.Advance(DocumentReceiver.MaxAge - IDocumentTasks.StrandedAfter);
        Assert.Equal(new DocumentSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.Empty(attempts.Seen);
        Assert.Equal(new DocumentSweep(0, 1, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(["DEAD_LETTER LEASE_EXPIRED"], Counted(attempts));

        Assert.Equal(new DocumentRecord(Id, Url, DocumentStatus.Failed, T0, "LEASE_EXPIRED", FetchedAt: _clock.GetUtcNow()), await _documents.GetAsync(Id, Ct));
        Assert.False(Marked);
    }

    [Fact]
    public async Task The_sweep_deletes_a_marker_whose_document_is_finished_after_a_day_and_one_with_no_document_after_a_week()
    {
        var order = await SubmittedAsync();
        _cloud.First = ("delete pending/", () => { _cloud.ChangesLeft = 0; return Task.CompletedTask; });
        Assert.IsType<JobOutcome.Retry>(await _work.RunAsync(order, 0, 3, Ct));
        foreach (var url in new[] { "https://news.example.test/a/2", "https://news.example.test/a/3" })
        {
            _cloud.ChangesLeft = 1;
            await Assert.ThrowsAsync<InvalidOperationException>(() => _documents.SubmitAsync([url], transient: false, Ct));
        }
        _cloud.ChangesLeft = null;
        Assert.Equal(3, _cloud.Names.Count(n => n.StartsWith("pending/", StringComparison.Ordinal)));

        _clock.Advance(DocumentReceiver.MaxAge - TimeSpan.FromTicks(1));
        Assert.Equal(new DocumentSweep(2, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(2));
        Assert.Equal(new DocumentSweep(0, 0, 1), await _sweeper.SweepAsync(Ct));
        _clock.Advance(CloudDocumentStore.AbandonedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(new DocumentSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(new DocumentSweep(0, 0, 2), await _sweeper.SweepAsync(Ct));

        Assert.Equal([$"documents/{Id}.json"], _cloud.Names);
    }

    [Fact]
    public async Task A_stray_object_is_counted_and_stops_no_sweep_and_no_submit()
    {
        await SubmittedAsync(transient: true);
        _cloud.Tasks.Clear();
        string[] strays = ["pending/", "pending/notes.txt", "transient/20261101-notes.txt"];
        foreach (var stray in strays) _cloud.Put(stray);
        _clock.Advance(IDocumentTasks.StrandedAfter);

        Assert.Equal(new DocumentSweep(1, 0, 0, Skipped: 3), await _sweeper.SweepAsync(Ct));
        Assert.Equal(DocumentStatus.Pending, Assert.Single(await _documents.SubmitAsync([Url], transient: false, Ct)).Status);

        Assert.Subset(_cloud.Names.ToHashSet(), strays.ToHashSet());
    }
}
