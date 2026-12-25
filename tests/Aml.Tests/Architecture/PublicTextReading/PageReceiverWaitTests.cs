using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PageReceiver))]
public class PageReceiverWaitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static PageId Id(int n) => PageId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    private static PageRecord Page(PageId id, PageStatus status) =>
        new(id, $"https://news.example.test/{id.ToString()[^4..]}", status, T0, Problem: status is PageStatus.Refused or PageStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == PageStatus.Pending ? null : T0);

    private sealed class Store : IPageStore
    {
        public ConcurrentDictionary<PageId, PageRecord> Pages { get; } = new();
        public ConcurrentQueue<int> Reads { get; } = new();

        public ConcurrentDictionary<PageId, PageStatus> ReceiptStatus { get; } = new();

        private int _polls;
        public int Polls => Volatile.Read(ref _polls);

        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
        {
            Reads.Enqueue(pageIds.Count);
            return Task.FromResult<IReadOnlyList<PageUnderJob>>([.. pageIds.Where(Pages.ContainsKey).Select(id => new PageUnderJob(Pages[id], new JobId("j-1"), new BatchId("b-1")))]);
        }

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct)
        {
            IReadOnlyList<PageReceipt> receipts = [.. pageIds.Where(Pages.ContainsKey).Select(id => Pages[id])
                .Select(p => new PageReceipt(p.PageId, p.Url, ReceiptStatus.TryRemove(p.PageId, out var said) ? said : p.Status, p.RequestedAt, p.Problem, p.FetchedAt))];
            Interlocked.Increment(ref _polls);
            return Task.FromResult(receipts);
        }

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    private static PageReceiver Service(Store store, ManualTimeProvider clock) => new(store, clock);

    private static async Task PollAsync(Store store, ManualTimeProvider clock, CancellationToken ct, TimeSpan? by = null)
    {
        var polls = store.Polls;
        await WaitingAsync(clock, ct);
        clock.Advance(by ?? PageReceiver.SettlePoll);
        await Wait.UntilAsync(() => Task.FromResult(store.Polls), n => n > polls, "the receipts to be read", ct);
    }

    private static Task<int> WaitingAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the read to wait", ct);

    [Fact]
    public async Task A_wait_of_zero_ends_at_once_leaving_the_pending_page_unyielded()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
        store.Pages[Id(2)] = Page(Id(2), PageStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2)], TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal([Id(2)], read.Select(p => p.PageId));
        Assert.Equal(0, store.Polls);
    }

    [Fact]
    public async Task A_page_that_settles_during_the_wait_is_yielded_when_the_store_shows_it_and_the_read_ends_then()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
        store.Pages[Id(2)] = Page(Id(2), PageStatus.Read);
        await using var read = Service(store, clock).GetAllAsync([Id(1), Id(2)], TimeSpan.FromSeconds(30), ct).GetAsyncEnumerator(ct);

        Assert.True(await read.MoveNextAsync());
        Assert.Equal(Id(2), read.Current.PageId);
        var next = read.MoveNextAsync().AsTask();
        await PollAsync(store, clock, ct);
        await WaitingAsync(clock, ct);
        Assert.False(next.IsCompleted);
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.True(await next);
        Assert.Equal((Id(1), PageStatus.Read), (read.Current.PageId, read.Current.Page!.Status));
        Assert.False(await read.MoveNextAsync());
        Assert.Equal((2, T0.AddSeconds(2)), (store.Polls, clock.GetUtcNow()));
    }

    [Fact]
    public async Task The_wait_passing_ends_the_read_with_the_rest_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);

        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(3), ct).ToListAsync(ct).AsTask();
        for (var poll = 0; poll < 3; poll++) await PollAsync(store, clock, ct);

        Assert.Empty(await reading);
        Assert.Equal(3, store.Polls);
    }

    [Fact]
    public async Task Five_hundred_stored_pages_are_read_in_chunks_of_twenty()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        PageId[] ids = [.. Enumerable.Range(1, 500).Select(Id)];
        foreach (var id in ids) store.Pages[id] = Page(id, PageStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal(ids, read.Select(p => p.PageId));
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
        PageId[] ids = [.. Enumerable.Range(1, count).Select(Id), Id(1)];
        foreach (var id in ids) store.Pages[id] = Page(id, PageStatus.Read);

        var reading = Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (refused) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
    }

    [Fact]
    public async Task A_page_pending_again_between_its_receipt_and_its_read_is_waited_for_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
        store.ReceiptStatus[Id(1)] = PageStatus.Read;
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct).AsTask();

        await PollAsync(store, clock, ct);
        await WaitingAsync(clock, ct);
        Assert.Equal([1, 1], store.Reads);
        Assert.False(reading.IsCompleted);
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Id(1), (PageStatus?)PageStatus.Read)], (await reading).Select(p => (p.PageId, p.Page?.Status)));
    }

    [Fact]
    public async Task A_wait_of_a_part_of_a_poll_interval_ends_with_a_poll_at_its_end()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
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
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), cancel.Token).ToListAsync(cancel.Token).AsTask();

        await WaitingAsync(clock, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.Equal(0, store.Polls);
    }

    [Fact]
    public async Task A_page_gone_while_waiting_is_yielded_null()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var store = new Store();
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Pending);
        var reading = Service(store, clock).GetAllAsync([Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct).AsTask();

        store.Pages.TryRemove(Id(1), out _);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Id(1), (PageRecord?)null)], (await reading).Select(p => (p.PageId, p.Page)));
    }
}
