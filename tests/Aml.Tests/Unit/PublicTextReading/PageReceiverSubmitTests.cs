using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PageReceiver))]
public class PageReceiverSubmitTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private sealed class Store(PageReceipt queued) : IPageStore
    {
        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StoredPage>>([]);

        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PageReceipt>>([queued]);

        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();

        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_page_the_day_s_job_left_is_answered_as_that_job_left_it()
    {
        var page = new PageReceipt(PageId.Of(Url), Url, PageStatus.Failed, T0, FetchedAt: T0);
        var pages = new PageReceiver(new Store(page), new ManualTimeProvider(T0));

        Assert.Equal(page, Assert.Single(await pages.SubmitAsync([Url], transient: false, TestContext.Current.CancellationToken)));
    }
}
