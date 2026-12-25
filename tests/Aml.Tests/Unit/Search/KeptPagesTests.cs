using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Search;

/// <summary>A run's kept pages (external-sources.md#grounding-search-source-3, #where-the-page-lives): settled through the
/// found-page gate with the allowlist the search was judged by, a page gone told as not read.</summary>
[Unit(typeof(KeptPages))]
public class KeptPagesTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a";

    private static SearchRun Run() => new(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
        Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Kept, PageId: PageId.Of(Url)), new SearchResult(1, 2, "https://other.example.org/b", "u", SearchResultOutcome.NotAllowed)],
        AllowedHosts: ["news.example.com"]);

    // A READ page on the run's allowlist is PINNED, one redirected off it PAGE_OFF_ALLOWLIST, a REFUSED one PAGE_NOT_READ; a page
    // gone, removed at the transient bound, is PAGE_NOT_READ with no status, never taken as read.
    [Theory]
    [InlineData("READ", "https://news.example.com/a", "READ", "PINNED", 1)]
    [InlineData("READ", "https://other.example.org/b", "READ", "PAGE_OFF_ALLOWLIST", 0)]
    [InlineData("REFUSED", "https://news.example.com/a", "REFUSED", "PAGE_NOT_READ", 0)]
    [InlineData("GONE", null, null, "PAGE_NOT_READ", 0)]
    public async Task A_kept_page_is_settled_by_the_gate_and_one_gone_is_told_as_not_read(string page, string? finalUrl, string? status, string use, int pinned)
    {
        var pages = new ScriptedPages();
        if (page != "GONE") pages.Pages[PageId.Of(Url)] = new PageRecord(PageId.Of(Url), Url, EnumCodes.ParseCode<PageStatus>(page), SearchedAt, FinalUrl: finalUrl, FetchedAt: SearchedAt);
        var kept = new KeptPages(pages, new SearchOptions(), new ManualTimeProvider(SearchedAt.AddMinutes(1)));

        var settled = await kept.SettleAsync(Run(), TestContext.Current.CancellationToken);

        var result = settled.Run.Results![0];
        Assert.Equal((status, use, pinned), (result.PageStatus is { } s ? EnumCodes.Code(s) : null, EnumCodes.Code(result.Use!.Value), settled.Pinned.Count));
        Assert.Equal(Run().Results![1], settled.Run.Results[1]);
    }
}
