using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Documents;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(DocumentReceiver))]
public class DocumentReceiverWaitTests
{
    private static DocumentRecord Document(DocumentId id, DocumentStatus status) =>
        new(id, $"https://news.example.test/{id.ToString()[^4..]}", status, T0, Problem: status is DocumentStatus.Refused or DocumentStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == DocumentStatus.Pending ? null : T0);

    private static DocumentReceiver Service(SettlingDocumentStore store, ManualTimeProvider clock) => new(store, clock);

    private static async Task PollAsync(SettlingDocumentStore store, ManualTimeProvider clock, CancellationToken ct, TimeSpan? by = null)
    {
        await WaitingAsync(clock, ct);
        var reads = store.Reads.Count;
        clock.Advance(by ?? DocumentReceiver.SettlePoll);
        await Wait.UntilAsync(() => Task.FromResult(store.Reads.Count), n => n > reads, "the documents to be read again", ct);
    }

    private static Task<int> WaitingAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the read to wait", ct);

    [Fact]
    public async Task A_wait_of_zero_ends_at_once_leaving_the_pending_document_unyielded()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);
        store.Documents[Numbered(2)] = Document(Numbered(2), DocumentStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync([Numbered(1), Numbered(2)], TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal([Numbered(2)], read.Select(p => p.DocumentId));
        Assert.Equal([2], store.Reads);
    }

    [Fact]
    public async Task A_document_that_settles_during_the_wait_is_yielded_when_the_store_shows_it_and_the_read_ends_then()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);
        store.Documents[Numbered(2)] = Document(Numbered(2), DocumentStatus.Read);
        await using var read = Service(store, clock).GetAllAsync([Numbered(1), Numbered(2)], TimeSpan.FromSeconds(30), ct).GetAsyncEnumerator(ct);

        Assert.True(await read.MoveNextAsync());
        Assert.Equal(Numbered(2), read.Current.DocumentId);
        var next = read.MoveNextAsync().AsTask();
        await PollAsync(store, clock, ct);
        await WaitingAsync(clock, ct);
        Assert.False(next.IsCompleted);
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.True(await next);
        Assert.Equal((Numbered(1), DocumentStatus.Read), (read.Current.DocumentId, read.Current.Record!.Status));
        Assert.False(await read.MoveNextAsync());
        Assert.Equal([2, 1, 1], store.Reads);
        Assert.Equal(T0.AddSeconds(2), clock.GetUtcNow());
    }

    [Fact]
    public async Task The_wait_passing_ends_the_read_with_the_rest_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);

        var reading = Service(store, clock).GetAllAsync([Numbered(1)], TimeSpan.FromSeconds(3), ct).ToListAsync(ct).AsTask();
        for (var poll = 0; poll < 3; poll++) await PollAsync(store, clock, ct);

        Assert.Empty(await reading);
        Assert.Equal([1, 1, 1, 1], store.Reads);
    }

    [Fact]
    public async Task Five_hundred_stored_documents_are_read_in_chunks_of_twenty()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new SettlingDocumentStore();
        DocumentId[] ids = [.. Enumerable.Range(1, 500).Select(Numbered)];
        foreach (var id in ids) store.Documents[id] = Document(id, DocumentStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal(ids, read.Select(p => p.DocumentId));
        Assert.Equal(Enumerable.Repeat(20, 25), store.Reads);
    }

    [Theory]
    [InlineData(500, 30, false)]
    [InlineData(501, 30, true)]
    [InlineData(501, 0, false)]
    public async Task A_wait_is_taken_for_at_most_500_distinct_ids(int count, int waitSeconds, bool refused)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new SettlingDocumentStore();
        DocumentId[] ids = [.. Enumerable.Range(1, count).Select(Numbered), Numbered(1)];
        foreach (var id in ids) store.Documents[id] = Document(id, DocumentStatus.Read);

        var reading = Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (refused) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
    }

    [Fact]
    public async Task A_wait_of_a_part_of_a_poll_interval_ends_with_a_poll_at_its_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Numbered(1)], TimeSpan.FromSeconds(2.5), ct).ToListAsync(ct).AsTask();

        await PollAsync(store, clock, ct);
        await PollAsync(store, clock, ct);
        await PollAsync(store, clock, ct, TimeSpan.FromSeconds(0.5));

        Assert.Empty(await reading);
        Assert.Equal((4, T0.AddSeconds(2.5)), (store.Reads.Count, clock.GetUtcNow()));
    }

    [Fact]
    public async Task A_cancellation_during_the_wait_ends_the_read()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new ManualTimeProvider(T0);
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Numbered(1)], TimeSpan.FromSeconds(30), cancel.Token).ToListAsync(cancel.Token).AsTask();

        await WaitingAsync(clock, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.Equal([1], store.Reads);
    }

    [Fact]
    public async Task A_document_gone_while_waiting_is_yielded_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new SettlingDocumentStore();
        store.Documents[Numbered(1)] = Document(Numbered(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Numbered(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct).AsTask();

        store.Documents.TryRemove(Numbered(1), out _);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Numbered(1), (DocumentRecord?)null)], (await reading).Select(p => (p.DocumentId, p.Record)));
    }
}
