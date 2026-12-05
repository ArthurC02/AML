using Aml.Core.Pages;
using Aml.Core.Ports;
using Aml.Services;

namespace Aml.Tests.Unit;

/// <summary>
/// readUrl's answer when the day's job ran between the page read and the queueing (external-sources.md#received-url-source-2):
/// the store returns the page as that job left it, and a page no longer PENDING is answered as stored (200), not as queued.
/// </summary>
public class PageServiceSubmitTests
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Reads no page (or a stale one), then on queueing finds the day's key used and returns <paramref name="queued"/>.</summary>
    private sealed class Store(PageRecord queued) : IPageStore
    {
        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) => Task.FromResult<PageRecord?>(null);

        public Task<PageRecord> QueueAsync(PageRecord page, NewJob job, CancellationToken ct) => Task.FromResult(queued);

        public Task<bool> SaveAsync(PageRecord page, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(PageStatus.Read, false)]
    [InlineData(PageStatus.Failed, false)]
    [InlineData(PageStatus.Refused, false)]
    [InlineData(PageStatus.Pending, true)]
    public async Task A_page_the_day_s_job_left_is_queued_only_while_it_is_PENDING(PageStatus left, bool queued)
    {
        var page = new PageRecord(PageUrl.PageId(Url), Url, left, T0, "j-1", "b-1", FetchedAt: left == PageStatus.Pending ? null : T0);
        var pages = new PageService(new Store(page), (_, _) => throw new NotSupportedException(), new ManualTimeProvider(T0));

        var answer = await pages.SubmitAsync(Url, TestContext.Current.CancellationToken);

        Assert.Equal((left, queued), (answer.Page.Status, answer.Queued));
    }

    /// <summary>Holds a page under whatever id is asked: what a store of an earlier database could answer.</summary>
    private sealed class AnyIdStore : IPageStore
    {
        public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) =>
            Task.FromResult<PageRecord?>(new PageRecord(pageId, Url, PageStatus.Read, T0, "j-1", "b-1", FetchedAt: T0));

        public Task<PageRecord> QueueAsync(PageRecord page, NewJob job, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> SaveAsync(PageRecord page, CancellationToken ct) => throw new NotSupportedException();
    }

    // getDocument and the pinning of a Case's pages: only the 64-digit form is looked up; the earlier 16-digit form names no page.
    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789abcdef", false)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", false)]
    public async Task Only_a_page_id_s_shape_is_looked_up(string pageId, bool found)
    {
        var pages = new PageService(new AnyIdStore(), (_, _) => throw new NotSupportedException(), new ManualTimeProvider(T0));
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal((found, found), ((await pages.GetAsync(pageId, ct)) is not null, Assert.Single(await pages.GetAllAsync([pageId], ct)) is not null));
    }
}
