using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;

namespace Aml.Tests.Unit.Pages;

/// <summary>
/// The many-page read as the pages settle (platform-contract.md, getDocuments; <see cref="PageReceiver.GetAllAsync"/>): stored
/// pages and unknown ids at once in the order asked, then, while the wait lasts, each page that settles, found by the receipts
/// of the pages still PENDING every <see cref="PageReceiver.SettlePoll"/>; the ids never yielded are the pages still PENDING.
/// The clock is a <see cref="ManualTimeProvider"/>: nothing sleeps.
/// </summary>
public class PageReceiverReadTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static string Id(int n) => n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture);

    private static PageRecord Page(string id, PageStatus status) =>
        new(id, $"https://news.example.test/{id[^4..]}", status, T0, Problem: status is PageStatus.Refused or PageStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == PageStatus.Pending ? null : T0);

    /// <summary>Pages in memory; every read counted, with its number of ids.</summary>
    private sealed class Store : IPageStore
    {
        public ConcurrentDictionary<string, PageRecord> Pages { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<int> Reads { get; } = new();

        /// <summary>The status the next receipt of a page says, once, whatever the page is by the time it is read: a page
        /// queued again between its receipt and its read.</summary>
        public ConcurrentDictionary<string, PageStatus> ReceiptStatus { get; } = new(StringComparer.Ordinal);

        private int _polls;
        public int Polls => Volatile.Read(ref _polls);

        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
        {
            Reads.Enqueue(pageIds.Count);
            return Task.FromResult<IReadOnlyList<PageUnderJob>>([.. pageIds.Where(Pages.ContainsKey).Select(id => new PageUnderJob(Pages[id], "j-1", "b-1"))]);
        }

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
        {
            IReadOnlyList<PageReceipt> receipts = [.. pageIds.Where(Pages.ContainsKey).Select(id => Pages[id])
                .Select(p => new PageReceipt(p.PageId, p.Url, ReceiptStatus.TryRemove(p.PageId, out var said) ? said : p.Status, p.RequestedAt, p.Problem, p.FetchedAt))];
            Interlocked.Increment(ref _polls); // counted once read, so a test changing a page after it changes the next poll only
            return Task.FromResult(receipts);
        }

        public Task<PageUnderJob?> GetAsync(string pageId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<string> pageIds, bool transient, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
        public Task ReleaseAsync(IReadOnlyList<string> pageIds, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
    }

    private static PageReceiver Service(Store store, ManualTimeProvider clock) => new(store, clock);

    // One poll: once the read has set its timer, the clock is moved by the poll interval (or by what is given) and the store's
    // receipts are read.
    private static async Task PollAsync(Store store, ManualTimeProvider clock, CancellationToken ct, TimeSpan? by = null)
    {
        var polls = store.Polls;
        await WaitingAsync(clock, ct);
        clock.Advance(by ?? PageReceiver.SettlePoll);
        await Wait.UntilAsync(() => Task.FromResult(store.Polls), n => n > polls, "the receipts to be read", ct);
    }

    // The read is in its delay, waiting for the next poll.
    private static Task<int> WaitingAsync(ManualTimeProvider clock, CancellationToken ct) =>
        Wait.UntilAsync(() => Task.FromResult(clock.TimersPending), n => n > 0, "the read to wait", ct);

    // Stored pages (READ, REFUSED, FAILED), an unknown id and an id of another shape come at once, each distinct id once, in
    // the order asked; with none pending the read ends at once, whatever the wait, and never polls.
    [Fact]
    public async Task Stored_pages_and_unknown_ids_come_at_once_in_order_and_the_read_ends_with_none_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        foreach (var (n, status) in new[] { (1, PageStatus.Read), (3, PageStatus.Refused), (4, PageStatus.Failed) }) store.Pages[Id(n)] = Page(Id(n), status);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2), Id(3), "QZMARK7", Id(4), Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct);

        Assert.Equal([(Id(1), (PageStatus?)PageStatus.Read), (Id(2), null), (Id(3), PageStatus.Refused), ("QZMARK7", null), (Id(4), PageStatus.Failed)],
            read.Select(p => (p.PageId, p.Page?.Status)));
        Assert.Equal(0, store.Polls);
    }

    // A wait of zero yields what is stored and ends at once: the PENDING page is never yielded, and nothing polls.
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

    // A page that settles during the wait is yielded at the poll that finds it, and the read ends then, before the wait is over.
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
        Assert.False(next.IsCompleted); // still PENDING at the first poll: back in its delay, nothing yielded
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.True(await next);
        Assert.Equal((Id(1), PageStatus.Read), (read.Current.PageId, read.Current.Page!.Status));
        Assert.False(await read.MoveNextAsync());
        Assert.Equal((2, T0.AddSeconds(2)), (store.Polls, clock.GetUtcNow()));
    }

    // The wait passing ends the read with the rest still PENDING, never yielded: a poll each second, the last at the wait's end.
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

    // Memory holds a chunk, not the request: 500 stored pages are read 20 at a time (PageReceiver.PagesPerRead), 25 reads.
    [Fact]
    public async Task Five_hundred_stored_pages_are_read_in_chunks_of_twenty()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        string[] ids = [.. Enumerable.Range(1, 500).Select(Id)];
        foreach (var id in ids) store.Pages[id] = Page(id, PageStatus.Read);

        var read = await Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.Zero, ct).ToListAsync(ct);

        Assert.Equal(ids, read.Select(p => p.PageId));
        Assert.Equal(Enumerable.Repeat(20, 25), store.Reads);
    }

    // The port's bound (IReceivedPages.MaxWaitedPageIds): a wait for 501 distinct ids is the caller's error, as on the platform
    // client; 500 with a wait (one id twice), or 501 with none, are read.
    [Theory]
    [InlineData(500, 30, false)]
    [InlineData(501, 30, true)]
    [InlineData(501, 0, false)]
    public async Task A_wait_is_taken_for_at_most_500_distinct_ids(int count, int waitSeconds, bool refused)
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        string[] ids = [.. Enumerable.Range(1, count).Select(Id), Id(1)];
        foreach (var id in ids) store.Pages[id] = Page(id, PageStatus.Read);

        var reading = Service(store, new ManualTimeProvider(T0)).GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct).AsTask();

        if (refused) await Assert.ThrowsAsync<ArgumentException>(() => reading);
        else Assert.Equal(count, (await reading).Count);
    }

    // A page whose receipt says READ but which is PENDING again by its read (queued again between the two) goes back to
    // waiting, not yielded; it is yielded once it settles.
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
        Assert.Equal([1, 1], store.Reads); // read again at the first poll, found PENDING
        Assert.False(reading.IsCompleted);
        store.Pages[Id(1)] = Page(Id(1), PageStatus.Read);
        await PollAsync(store, clock, ct);

        Assert.Equal([(Id(1), (PageStatus?)PageStatus.Read)], (await reading).Select(p => (p.PageId, p.Page?.Status)));
    }

    // A page released (or past the one-day bound) while the read waits has no receipt: it is yielded null.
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

    // A wait that is not a whole number of polls: 2.5 s polls at 1 s, 2 s and 2.5 s, the last at the wait's end.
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

    // The caller's cancellation during the wait's delay ends the read as itself.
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
}
