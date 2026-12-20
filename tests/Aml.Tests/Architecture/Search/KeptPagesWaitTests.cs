using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

/// <summary>The kept pages' wait bound (external-sources.md#grounding-search-source-3, #where-the-page-lives): before
/// Search:MaxWaitMinutes a PENDING page is waited for; from it on the pages are read with no wait, as they stand, and only a page
/// PENDING all along is PAGE_NOT_SETTLED; a page queued again after the search, or gone, is still waited for.</summary>
[Architecture(typeof(KeptPages))]
public class KeptPagesWaitTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a";
    private static readonly SearchOptions Options = new() { AllowedHosts = ["news.example.com"] };

    // page: PENDING_BEFORE (requested before the search), PENDING_AFTER (queued again after it), GONE (no page has the id).
    [Theory]
    [InlineData(59, "PENDING_BEFORE", 30, null, 0)]
    [InlineData(60, "PENDING_BEFORE", 0, "PAGE_NOT_SETTLED", 0)]
    [InlineData(60, "PENDING_AFTER", 0, null, 0)]
    [InlineData(60, "GONE", 0, null, 1)]
    public async Task A_pending_page_is_waited_for_until_MaxWait_unless_it_went_or_was_queued_again(int minutesAfterSearch, string page, int waitSeconds,
        string? use, int resubmits)
    {
        var id = PageId.Of(Url);
        var pages = new ScriptedPages();
        if (page != "GONE") pages.Pages[id] = new PageRecord(id, Url, PageStatus.Pending, SearchedAt.AddMinutes(page == "PENDING_AFTER" ? 1 : -1));
        var run = new SearchRun(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
            Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Kept, PageId: id, PageStatus: PageStatus.Pending)]);
        var kept = new KeptPages(pages, Options, new ManualTimeProvider(SearchedAt.AddMinutes(minutesAfterSearch)));

        var settle = kept.SettleAsync(run, TestContext.Current.CancellationToken);

        if (use is null) Assert.Equal(KeptPages.PagesPending, (await Assert.ThrowsAsync<PagesPendingException>(() => settle)).Message);
        else Assert.Equal((use, 0), Outcome(await settle));
        Assert.Equal([TimeSpan.FromSeconds(waitSeconds)], pages.Waits);
        Assert.Equal(Enumerable.Repeat((Url, true), resubmits), pages.Submits.Select(s => (Assert.Single(s.Urls), s.Transient)));
    }

    private static (string, int) Outcome(SettledSearch s) => (EnumCodes.Code(Assert.Single(s.Settled.Values).Use!.Value), s.Pinned.Count);
}
