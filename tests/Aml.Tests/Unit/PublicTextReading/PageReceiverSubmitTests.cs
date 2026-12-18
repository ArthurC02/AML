using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The submit of received URLs (external-sources.md#received-url-source-2, platform-contract.md, reuse): which stored pages are
/// answered as they are and which are queued for a fetch, and a page the day's job left between the read and the queueing.
/// </summary>
[Unit(typeof(PageReceiver))]
public class PageReceiverSubmitTests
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

    [Theory]
    [InlineData(PageStatus.Read)]
    [InlineData(PageStatus.Failed)]
    [InlineData(PageStatus.Refused)]
    [InlineData(PageStatus.Pending)]
    public async Task A_page_the_day_s_job_left_is_answered_as_that_job_left_it(PageStatus left)
    {
        var page = new PageReceipt(PageId.Of(Url), Url, left, T0, FetchedAt: left == PageStatus.Pending ? null : T0);
        var pages = new PageReceiver(new Store(queued: page), new ManualTimeProvider(T0));

        var answer = Assert.Single(await pages.SubmitAsync([Url], transient: false, TestContext.Current.CancellationToken));

        Assert.Equal(left, answer.Status);
    }
}
