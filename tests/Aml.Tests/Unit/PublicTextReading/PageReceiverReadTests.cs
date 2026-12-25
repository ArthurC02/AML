using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PageReceiver))]
public class PageReceiverReadTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static PageId Id(int n) => PageId.Parse(n.ToString("x64", System.Globalization.CultureInfo.InvariantCulture));

    private static PageRecord Page(PageId id, PageStatus status) =>
        new(id, $"https://news.example.test/{id.ToString()[^4..]}", status, T0, Problem: status is PageStatus.Refused or PageStatus.Failed ? "ROBOTS_DISALLOWED" : null,
            FetchedAt: status == PageStatus.Pending ? null : T0);

    private sealed class Store : IPageStore
    {
        public Dictionary<PageId, PageRecord> Pages { get; } = [];

        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PageUnderJob>>([.. pageIds.Where(Pages.ContainsKey).Select(id => new PageUnderJob(Pages[id], new JobId("j-1"), new BatchId("b-1")))]);

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Stored_pages_and_unknown_ids_come_at_once_in_order_and_the_read_ends_with_none_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Store();
        foreach (var (n, status) in new[] { (1, PageStatus.Read), (3, PageStatus.Refused), (4, PageStatus.Failed) }) store.Pages[Id(n)] = Page(Id(n), status);

        var read = await new PageReceiver(store, new ManualTimeProvider(T0)).GetAllAsync([Id(1), Id(2), Id(3), Id(4), Id(1)], TimeSpan.FromSeconds(30), ct).ToListAsync(ct);

        Assert.Equal([(Id(1), (PageStatus?)PageStatus.Read), (Id(2), null), (Id(3), PageStatus.Refused), (Id(4), PageStatus.Failed)],
            read.Select(p => (p.PageId, p.Page?.Status)));
    }
}
