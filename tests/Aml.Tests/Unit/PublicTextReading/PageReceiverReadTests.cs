using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The many-page read (platform-contract.md, getDocuments; <see cref="PageReceiver.GetAllAsync"/>): stored pages and
/// unknown ids at once in the order asked, and with none pending no wait; the waits are PageReceiverWaitTests.
/// </summary>
[Unit(typeof(PageReceiver))]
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
}
