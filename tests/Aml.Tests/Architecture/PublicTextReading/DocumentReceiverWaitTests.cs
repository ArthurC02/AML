using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver))]
public class DocumentReceiverWaitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static DocumentId Id(int n) => DocumentId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    private static DocumentRecord Document(DocumentId id, DocumentStatus status) =>
        new(id, $"https://news.example.test/{id.ToString()[^4..]}", status, T0, Problem: status is DocumentStatus.Refused or DocumentStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == DocumentStatus.Pending ? null : T0);

    private sealed class Store : IDocumentStore
    {
        public ConcurrentDictionary<DocumentId, DocumentRecord> Documents { get; } = new();
        public ConcurrentQueue<int> Reads { get; } = new();

        public ConcurrentDictionary<DocumentId, DocumentStatus> ReceiptStatus { get; } = new();

        private int _polls;
        public int Polls => Volatile.Read(ref _polls);

        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
        {
            Reads.Enqueue(documentIds.Count);
            return Task.FromResult<IReadOnlyList<DocumentUnderJob>>([.. documentIds.Where(Documents.ContainsKey).Select(id => new DocumentUnderJob(Documents[id], new JobId("j-1"), new BatchId("b-1")))]);
        }

        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct)
        {
            IReadOnlyList<DocumentReceipt> receipts = [.. documentIds.Where(Documents.ContainsKey).Select(id => Documents[id])
                .Select(p => new DocumentReceipt(p.DocumentId, p.Url, ReceiptStatus.TryRemove(p.DocumentId, out var said) ? said : p.Status, p.RequestedAt, p.Problem, p.FetchedAt))];
            Interlocked.Increment(ref _polls);
            return Task.FromResult(receipts);
        }

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    private static DocumentReceiver Service(Store store, ManualTimeProvider clock) => new(store, clock);

    private static async Task PollAsync(Store store, ManualTimeProvider clock, CancellationToken ct, TimeSpan? by = null)
    {
        var polls = store.Polls;
        await WaitingAsync(clock, ct);
        clock.Advance(by ?? DocumentReceiver.SettlePoll);
        await Wait.UntilAsync(() => Task.FromResult(store.Polls), n => n > polls, "the receipts to be read", ct);
    }

    private static Task<int> WaitingAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the read to wait", ct);

    [Fact]
    public async Task A_wait_of_zero_ends_at_once_leaving_the_pending_document_unyielded()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        store.Documents[Id(2)] = Document(Id(2), DocumentStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2)], TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal([Id(2)], read.Select(p => p.DocumentId));
        Assert.Equal(0, store.Polls);
    }

    [Fact]
    public async Task A_document_that_settles_during_the_wait_is_yielded_when_the_store_shows_it_and_the_read_ends_then()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        store.Documents[Id(2)] = Document(Id(2), DocumentStatus.Read);
        await using var read = Service(store, clock).GetAllAsync([Id(1), Id(2)], TimeSpan.FromSeconds(30), ct).GetAsyncEnumerator(ct);

        Assert.True(await read.MoveNextAsync());
        Assert.Equal(Id(2), read.Current.DocumentId);
        var next = read.MoveNextAsync().AsTask();
        await PollAsync(store, clock, ct);
        await WaitingAsync(clock, ct);
        Assert.False(next.IsCompleted);
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.True(await next);
        Assert.Equal((Id(1), DocumentStatus.Read), (read.Current.DocumentId, read.Current.Record!.Status));
        Assert.False(await read.MoveNextAsync());
        Assert.Equal((2, T0.AddSeconds(2)), (store.Polls, clock.GetUtcNow()));
    }

    [Fact]
    public async Task The_wait_passing_ends_the_read_with_the_rest_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);

        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(3), ct).ToListAsync(ct).AsTask();
        for (var poll = 0; poll < 3; poll++) await PollAsync(store, clock, ct);

        Assert.Empty(await reading);
        Assert.Equal(3, store.Polls);
    }

    [Fact]
    public async Task Five_hundred_stored_documents_are_read_in_chunks_of_twenty()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        DocumentId[] ids = [.. Enumerable.Range(1, 500).Select(Id)];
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
        var store = new Store();
        DocumentId[] ids = [.. Enumerable.Range(1, count).Select(Id), Id(1)];
        foreach (var id in ids) store.Documents[id] = Document(id, DocumentStatus.Read);

        var reading = Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (refused) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
    }

    [Fact]
    public async Task A_document_pending_again_between_its_receipt_and_its_read_is_waited_for_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        store.ReceiptStatus[Id(1)] = DocumentStatus.Read;
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct).AsTask();

        await PollAsync(store, clock, ct);
        await WaitingAsync(clock, ct);
        Assert.Equal([1, 1], store.Reads);
        Assert.False(reading.IsCompleted);
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Id(1), (DocumentStatus?)DocumentStatus.Read)], (await reading).Select(p => (p.DocumentId, p.Record?.Status)));
    }

    [Fact]
    public async Task A_wait_of_a_part_of_a_poll_interval_ends_with_a_poll_at_its_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(2.5), ct).ToListAsync(ct).AsTask();

        await PollAsync(store, clock, ct);
        await PollAsync(store, clock, ct);
        await PollAsync(store, clock, ct, TimeSpan.FromSeconds(0.5));

        Assert.Empty(await reading);
        Assert.Equal((3, T0.AddSeconds(2.5)), (store.Polls, clock.GetUtcNow()));
    }

    [Fact]
    public async Task A_cancellation_during_the_wait_ends_the_read()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), cancel.Token).ToListAsync(cancel.Token).AsTask();

        await WaitingAsync(clock, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.Equal(0, store.Polls);
    }

    [Fact]
    public async Task A_document_gone_while_waiting_is_yielded_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Documents[Id(1)] = Document(Id(1), DocumentStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct).AsTask();

        store.Documents.TryRemove(Id(1), out _);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Id(1), (DocumentRecord?)null)], (await reading).Select(p => (p.DocumentId, p.Record)));
    }
}
