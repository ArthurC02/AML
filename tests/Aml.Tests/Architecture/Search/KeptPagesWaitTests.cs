using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

/// <summary>The kept pages' wait bound (external-sources.md#grounding-search-source-3, #where-the-page-lives) and the transient
/// bound it must stay below (platform-contract.md#transient-bound).</summary>
[Architecture(typeof(KeptPages), typeof(SearchOptions))]
public class KeptPagesWaitTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a", Gone = "https://news.example.com/gone";

    // Before Search:MaxWaitMinutes a PENDING page is waited for; from it on the pages are read with no wait and it is
    // PAGE_NOT_SETTLED. A page gone is not waited for: it comes to nothing, whatever the time.
    [Theory]
    [InlineData(59, 30, null)]
    [InlineData(60, 0, "PAGE_NOT_SETTLED")]
    public async Task A_pending_page_is_waited_for_until_MaxWait(int minutesAfterSearch, int waitSeconds, string? use)
    {
        var id = PageId.Of(Url);
        var pages = new ScriptedPages { Pages = { [id] = new PageRecord(id, Url, PageStatus.Pending, SearchedAt) } };
        var run = new SearchRun(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
            Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Kept, PageId: id), new SearchResult(1, 2, Gone, "g", SearchResultOutcome.Kept, PageId: PageId.Of(Gone))],
            AllowedHosts: ["news.example.com"]);
        var kept = new KeptPages(pages, new SearchOptions(), new ManualTimeProvider(SearchedAt.AddMinutes(minutesAfterSearch)));

        var settle = kept.SettleAsync(run, TestContext.Current.CancellationToken);

        if (use is null) Assert.Equal(KeptPages.PagesPending, (await Assert.ThrowsAsync<PagesPendingException>(() => settle)).Message);
        else Assert.Equal([(PageStatus.Pending, use), (null, "PAGE_NOT_READ")], (await settle).Run.Results!.Select(r => (r.PageStatus, EnumCodes.Code(r.Use!.Value))));
        if (use is not null) Assert.Equal(2, (await settle).Run.PagesNotRead);
        Assert.Equal([TimeSpan.FromSeconds(waitSeconds)], pages.Waits);
    }

    // A run's longest life against the 120 minutes a transient page is held: the defaults come to 90 (60 of wait; 7 attempts of 2: the
    // one that asks, the one begun as the wait ends, 5 released; 3 leases of 5; 40 s of back-offs; 10 polls of 2 s), and each setting
    // raised to the bound starts, past it does not, unless the host runs no search.
    [Theory]
    [InlineData(60, 120, 300, 3, 5, 10, 2, 90.0, true)]
    [InlineData(90, 120, 300, 3, 5, 10, 2, 120.0, true)]
    [InlineData(90.5, 120, 300, 3, 5, 10, 2, 120.5, false)]
    [InlineData(60, 120, 901, 3, 5, 10, 2, 120.05, false)]
    [InlineData(60, 420, 421, 3, 5, 10, 2, 131.05, false)]
    [InlineData(60, 120, 300, 8, 5, 10, 2, 135.8333, false)]
    [InlineData(60, 120, 300, 3, 20, 10, 2, 120.5, false)]
    [InlineData(60, 120, 300, 3, 5, 500, 2, 122.6667, false)]
    [InlineData(60, 120, 300, 3, 5, 10, 200, 123.0, false)]
    [InlineData(60, 120, 300, 100, 5, 10, 2, null, false)]
    public void A_host_whose_runs_could_outlast_their_pages_does_not_start(double waitMinutes, int timeoutSeconds, int leaseSeconds, int attempts, int releases,
        int retrySeconds, int pollSeconds, double? longestMinutes, bool starts)
    {
        var search = new SearchOptions { MaxWait = TimeSpan.FromMinutes(waitMinutes) };
        var batch = new BatchOptions
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            Lease = TimeSpan.FromSeconds(leaseSeconds),
            MaxAttempts = attempts,
            MaxReleases = releases,
            RetryDelay = TimeSpan.FromSeconds(retrySeconds),
            PollInterval = TimeSpan.FromSeconds(pollSeconds),
        };

        if (longestMinutes is { } minutes) Assert.Equal(minutes, search.LongestRun(batch).TotalMinutes, 4);
        var refused = Record.Exception(() => search.Validate(batch, searches: true));

        Assert.Equal((TimeSpan.FromMinutes(120), starts), (PageReceiver.TransientFor, refused is null));
        if (!starts) Assert.Contains("Search:MaxWaitMinutes, Batch:Timeout, Batch:Lease, Batch:MaxAttempts, Batch:MaxReleases, Batch:RetryDelay or Batch:PollInterval",
            Assert.IsType<InvalidOperationException>(refused).Message, StringComparison.Ordinal);
        search.Validate(batch, searches: false);
    }
}
