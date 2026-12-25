using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>The rules of the page store's port (platform-contract.md#operations), each row on both stores: the database's
/// and the bucket's.</summary>
[Integration(typeof(PageStore), typeof(CloudPageStore))]
public sealed class PageStoreRulesTests : IDisposable
{
    public enum Store { Database, Bucket }

    private const string Url = "https://news.example.test/a/1";
    private const string Other = "https://news.example.test/a/2";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly PageId Id = PageId.Of(Url);

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly TestDatabase _db = new();
    private readonly CloudStandIn _cloud;

    public PageStoreRulesTests() => _cloud = new(_clock);

    public void Dispose()
    {
        _db.Dispose();
        _cloud.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (IPageStore Store, LocalPages Pages) Open(Store store)
    {
        IPageStore opened = store == Store.Database ? new PageStore(_db.Db) : _cloud.Store();
        return (opened, new(opened, (u, _) => Task.FromResult(new PageFetch(u.AbsoluteUri, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。")), _clock));
    }

    private static async Task ReadNowAsync(LocalPages pages, string url, bool transient)
    {
        var queued = await pages.SubmittedPageAsync(url, transient, Ct);
        await pages.FetchAsync(new PageJob(queued.PageId, url), (await pages.StoredAsync(queued.PageId, Ct)).JobId, lastAttempt: true, () => Task.CompletedTask, Ct);
    }

    private static async Task<bool> KeptAsync(IPageStore store) =>
        Assert.Single(await store.SubmittedAsync([Id], transient: true, DateTimeOffset.MinValue, DateTimeOffset.MinValue, Ct)).Kept;

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_page_submitted_twice_a_day_is_one_page_under_one_job_and_read_back_whole(Store kind)
    {
        var (store, pages) = Open(kind);
        var first = Assert.Single(await pages.SubmitAsync([Url], transient: false, Ct));
        var pending = await pages.StoredAsync(Id, Ct);
        var job = PageFetcher.Job(first);
        _clock.Advance(TimeSpan.FromHours(1));
        await pages.SubmitAsync([Url], transient: false, Ct);

        Assert.Equal(new PageReceipt(Id, Url, PageStatus.Pending, T0), first);
        Assert.Equal(new PageUnderJob(new PageRecord(Id, Url, PageStatus.Pending, T0), job.JobId, job.BatchId), pending);
        Assert.Equal(pending, await pages.StoredAsync(Id, Ct));

        await ReadNowAsync(pages, Url, transient: false);
        var read = await pages.StoredAsync(Id, Ct);
        Assert.Equal((PageStatus.Read, T0, _clock.GetUtcNow(), "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。", "王大明"),
            (read.Page.Status, read.Page.RequestedAt, read.Page.FetchedAt!.Value, read.Page.ContentHash, read.Page.Title, read.Page.Text, Assert.Single(read.Page.Persons!).Name));
        var receipt = new PageReceipt(Id, Url, PageStatus.Read, T0, FetchedAt: _clock.GetUtcNow());
        Assert.Equal([receipt], await store.GetReceiptsAsync([Id, PageId.Of(Other)], Ct));
        Assert.Equal(JsonSerializer.Serialize(read, AmlJson.Options), JsonSerializer.Serialize(Assert.Single(await store.GetAllAsync([Id, PageId.Of(Other)], Ct)), AmlJson.Options));
        Assert.Null(await store.GetAsync(PageId.Of(Other), Ct));
    }

    // Kept wins, whichever submit came first and whether the page was read between them.
    [Theory]
    [InlineData(Store.Database, false, true, false, true)]
    [InlineData(Store.Database, true, false, false, true)]
    [InlineData(Store.Database, true, false, true, true)]
    [InlineData(Store.Database, true, true, true, false)]
    [InlineData(Store.Bucket, false, true, false, true)]
    [InlineData(Store.Bucket, true, false, false, true)]
    [InlineData(Store.Bucket, true, false, true, true)]
    [InlineData(Store.Bucket, true, true, true, false)]
    public async Task Kept_wins_over_transient(Store kind, bool firstTransient, bool secondTransient, bool readBetween, bool kept)
    {
        var (store, pages) = Open(kind);
        if (readBetween) await ReadNowAsync(pages, Url, firstTransient);
        else await pages.SubmitAsync([Url], firstTransient, Ct);

        await pages.SubmitAsync([Url], secondTransient, Ct);

        Assert.Equal(kept, await KeptAsync(store));
    }

    // Only the job the page is under stores an outcome; its READ or REFUSED is final, its FAILED is not.
    [Theory]
    [InlineData(Store.Database, PageStatus.Read, false)]
    [InlineData(Store.Database, PageStatus.Refused, false)]
    [InlineData(Store.Database, PageStatus.Failed, true)]
    [InlineData(Store.Bucket, PageStatus.Read, false)]
    [InlineData(Store.Bucket, PageStatus.Refused, false)]
    [InlineData(Store.Bucket, PageStatus.Failed, true)]
    public async Task An_outcome_is_stored_only_under_the_page_s_job_and_never_over_a_final_one(Store kind, PageStatus outcome, bool again)
    {
        var (store, pages) = Open(kind);
        await pages.SubmitAsync([Url], transient: false, Ct);
        var queued = await pages.StoredAsync(Id, Ct);
        PageUnderJob Ended(PageStatus status, string? problem) => queued with { Page = queued.Page with { Status = status, Problem = problem, FetchedAt = T0 } };

        Assert.False(await store.SaveAsync(Ended(outcome, "ANOTHER") with { JobId = new JobId("another") }, Ct));
        Assert.True(await store.SaveAsync(Ended(outcome, "FIRST"), Ct));
        Assert.Equal(again, await store.SaveAsync(Ended(PageStatus.Refused, "SECOND"), Ct));

        var stored = (await pages.StoredAsync(Id, Ct)).Page;
        Assert.Equal((again ? PageStatus.Refused : outcome, again ? "SECOND" : "FIRST", T0), (stored.Status, stored.Problem, stored.RequestedAt));
        Assert.False(await store.SaveAsync(Ended(outcome, null) with { Page = Ended(outcome, null).Page with { PageId = PageId.Of(Other) } }, Ct));
    }

    // Two searches share a page: the later one's submit is its latest request, the page read meanwhile answered as it is, so it is
    // there until the bound counted from then; its own request time stays.
    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_page_another_search_submits_again_is_held_from_that_request(Store kind)
    {
        var (store, pages) = Open(kind);
        await ReadNowAsync(pages, Url, transient: true);
        _clock.Advance(PageReceiver.TransientFor - TimeSpan.FromTicks(1));
        var receipt = Assert.Single(await pages.SubmitAsync([Url], transient: true, Ct));

        _clock.Advance(PageReceiver.TransientFor - TimeSpan.FromTicks(1));
        await pages.RunBoundAsync(Ct);
        var held = await store.GetAsync(Id, Ct);
        _clock.Advance(TimeSpan.FromTicks(1));
        await pages.RunBoundAsync(Ct);

        Assert.Equal((new PageReceipt(Id, Url, PageStatus.Read, T0, FetchedAt: T0), T0), (receipt, held!.Page.RequestedAt));
        Assert.Null(await store.GetAsync(Id, Ct));
        Assert.Equal(PageStatus.Pending, Assert.Single(await pages.SubmitAsync([Url], transient: true, Ct)).Status);
    }

    // The transient bound, run by a submit of another URL: at the bound the page goes, a tick before it stays; never PENDING, never kept.
    [Theory]
    [InlineData(Store.Database, true, true, 0, true)]
    [InlineData(Store.Database, true, true, -1, false)]
    [InlineData(Store.Database, true, false, 0, false)]
    [InlineData(Store.Database, false, true, 0, false)]
    [InlineData(Store.Bucket, true, true, 0, true)]
    [InlineData(Store.Bucket, true, true, -1, false)]
    [InlineData(Store.Bucket, true, false, 0, false)]
    [InlineData(Store.Bucket, false, true, 0, false)]
    public async Task A_transient_page_goes_at_its_bound_with_the_next_submit(Store kind, bool transient, bool read, int ticks, bool removed)
    {
        var (store, pages) = Open(kind);
        if (read) await ReadNowAsync(pages, Url, transient);
        else await pages.SubmitAsync([Url], transient, Ct);
        _clock.Advance(PageReceiver.TransientFor + TimeSpan.FromTicks(ticks));

        await pages.SubmitAsync([Other], transient: false, Ct);

        Assert.Equal(removed, await store.GetAsync(Id, Ct) is null);
    }

    // PENDING a day, then submitted again: under the new day's job, its request time new, so the bound counts from it; what the
    // earlier job then says is not stored.
    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task A_page_submitted_again_a_day_later_is_under_the_new_job_and_its_bound_starts_anew(Store kind)
    {
        var (store, pages) = Open(kind);
        await pages.SubmitAsync([Url], transient: true, Ct);
        var earlier = await pages.StoredAsync(Id, Ct);
        _clock.Advance(PageReceiver.MaxAge);
        var again = Assert.Single(await pages.SubmitAsync([Url], transient: true, Ct));
        var later = await pages.StoredAsync(Id, Ct);

        Assert.Equal(new PageReceipt(Id, Url, PageStatus.Pending, T0 + PageReceiver.MaxAge), again);
        Assert.NotEqual(earlier.JobId, later.JobId);
        Assert.False(await store.SaveAsync(earlier with { Page = earlier.Page with { Status = PageStatus.Refused } }, Ct));
        Assert.True(await store.SaveAsync(later with { Page = later.Page with { Status = PageStatus.Refused, Problem = "P", FetchedAt = _clock.GetUtcNow() } }, Ct));
        _clock.Advance(PageReceiver.TransientFor - TimeSpan.FromTicks(1));
        await pages.RunBoundAsync(Ct);
        Assert.NotNull(await store.GetAsync(Id, Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        await pages.RunBoundAsync(Ct);
        Assert.Null(await store.GetAsync(Id, Ct));
    }

    [Theory]
    [InlineData(Store.Database)]
    [InlineData(Store.Bucket)]
    public async Task Many_pages_are_answered_each_at_its_place(Store kind)
    {
        var (store, pages) = Open(kind);
        string[] urls = [.. Enumerable.Range(1, 40).Select(i => $"https://news.example.test/many/{i}")];

        var answered = await pages.SubmitAsync(urls, transient: true, Ct);

        Assert.Equal(urls, answered.Select(p => p.Url));
        Assert.Equal(urls.Order(StringComparer.Ordinal), (await store.GetAllAsync([.. urls.Select(PageId.Of)], Ct)).Select(p => p.Page.Url).Order(StringComparer.Ordinal));
        _clock.Advance(PageReceiver.MaxAge);
        await Task.WhenAll((await store.GetAllAsync([.. urls.Select(PageId.Of)], Ct)).Select(p => store.SaveAsync(p with { Page = p.Page with { Status = PageStatus.Refused, Problem = "P" } }, Ct)));
        await pages.RunBoundAsync(Ct);
        Assert.Empty(await store.GetReceiptsAsync([.. urls.Select(PageId.Of)], Ct));
    }
}
