using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The submit of received URLs (external-sources.md#received-url-source-2, platform-contract.md, reuse): a kept page
/// read is reused whatever its age, any other within a day.
/// </summary>
[Architecture(typeof(PageReceiver))]
public class PageReceiverDayBoundTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Holds <paramref name="stored"/> (or no page) when submitted; on queueing records the pages and returns
    /// <paramref name="queued"/>, or each page as queued.</summary>
    private sealed class Store(StoredPage? stored = null, PageReceipt? queued = null) : IPageStore
    {
        public List<PageReceipt> Queued { get; } = [];

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset before, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredPage>>(stored is null ? [] : [stored]);

        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct)
        {
            Queued.AddRange(pages.Select(p => p.Page));
            return Task.FromResult<IReadOnlyList<PageReceipt>>([.. pages.Select(p => queued ?? p.Page)]);
        }

        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();

        public Task ReleaseAsync(IReadOnlyList<PageId> pageIds, DateTimeOffset before, CancellationToken ct) => throw new NotSupportedException();
    }

    // A kept page READ is answered as stored whatever its age (decisions.md, sources and list types: the platform keeps what it
    // read of a news URL so that the same URL is answered at once); a kept page REFUSED or FAILED, and a transient page READ,
    // only within a day (the one-day bound is the transient page's), else queued again; whether the submit is transient does
    // not change it. A page PENDING, or one with no fetch time, is queued (today's job, or a new one). Seconds old -1: no fetch time.
    [Theory]
    [InlineData(true, false, PageStatus.Read, 86_400, false)]
    [InlineData(true, false, PageStatus.Read, 30 * 86_400, false)]
    [InlineData(true, false, PageStatus.Read, 400 * 86_400, false)]
    [InlineData(true, false, PageStatus.Failed, 86_399, false)]
    [InlineData(true, false, PageStatus.Failed, 86_400, true)]
    [InlineData(true, false, PageStatus.Refused, 86_400, true)]
    [InlineData(true, true, PageStatus.Refused, 86_399, false)]
    [InlineData(true, true, PageStatus.Refused, 86_400, true)]
    [InlineData(true, true, PageStatus.Failed, 86_399, false)]
    [InlineData(true, true, PageStatus.Failed, 86_400, true)]
    [InlineData(false, true, PageStatus.Read, 86_399, false)]
    [InlineData(false, true, PageStatus.Read, 86_400, true)]
    [InlineData(true, false, PageStatus.Pending, -1, true)]
    [InlineData(false, true, PageStatus.Pending, -1, true)]
    [InlineData(true, false, PageStatus.Read, -1, true)]
    public async Task A_kept_page_read_is_reused_whatever_its_age_any_other_within_a_day(bool kept, bool transient, PageStatus status, int secondsOld, bool queued)
    {
        var now = T0.AddSeconds(Math.Max(secondsOld, 0));
        var page = new PageReceipt(PageId.Of(Url), Url, status, T0, FetchedAt: secondsOld < 0 ? null : T0);
        var store = new Store(new StoredPage(page, kept));
        var pages = new PageReceiver(store, new ManualTimeProvider(now));

        var answer = Assert.Single(await pages.SubmitAsync([Url], transient, TestContext.Current.CancellationToken));

        Assert.Equal(queued ? new PageReceipt(page.PageId, Url, PageStatus.Pending, now) : page, answer);
        Assert.Equal(queued ? 1 : 0, store.Queued.Count);
    }

}
