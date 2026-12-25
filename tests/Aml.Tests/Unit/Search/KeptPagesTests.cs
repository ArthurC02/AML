using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Search;

/// <summary>A run's kept pages (external-sources.md#grounding-search-source-3, #where-the-page-lives): submitted transient in
/// one call, settled through the found-page gate, a page gone submitted again, a failed release only told.</summary>
[Unit(typeof(KeptPages))]
public class KeptPagesTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a";
    private static readonly SearchOptions Options = new() { AllowedHosts = ["news.example.com"] };

    private static SearchRun Run() => new(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
        Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Kept, PageId: PageId.Of(Url), PageStatus: PageStatus.Pending)]);

    // Within the run's wait: a READ page on the allowlist is PINNED, a REFUSED one PAGE_NOT_READ; a page gone is submitted again,
    // transient, and the job waits for it (SEARCH_PAGES_PENDING).
    [Theory]
    [InlineData("READ", "PINNED", 1, 0)]
    [InlineData("REFUSED", "PAGE_NOT_READ", 0, 0)]
    [InlineData("GONE", null, 0, 1)]
    public async Task A_kept_page_within_the_wait_is_settled_by_the_gate_or_submitted_again_when_gone(string page, string? use, int pinned, int resubmits)
    {
        var pages = new ScriptedPages();
        if (page != "GONE") pages.Pages[PageId.Of(Url)] = new PageRecord(PageId.Of(Url), Url, EnumCodes.ParseCode<PageStatus>(page), SearchedAt, FinalUrl: Url, FetchedAt: SearchedAt);
        var kept = new KeptPages(pages, Options, new ManualTimeProvider(SearchedAt.AddMinutes(1)));

        var settle = kept.SettleAsync(Run(), TestContext.Current.CancellationToken);

        if (use is null) Assert.Equal(KeptPages.PagesPending, (await Assert.ThrowsAsync<PagesPendingException>(() => settle)).Message);
        else Assert.Equal((use, pinned), Outcome(await settle));
        Assert.Equal(Enumerable.Repeat((Url, true), resubmits), pages.Submits.Select(s => (Assert.Single(s.Urls), s.Transient)));
    }

    private static (string, int) Outcome(SettledSearch s) => (EnumCodes.Code(Assert.Single(s.Settled.Values).Use!.Value), s.Pinned.Count);

    [Fact]
    public async Task Only_kept_results_are_submitted_in_one_transient_call_and_each_receipt_lands_on_its_own_result()
    {
        var pages = new ScriptedPages { Receipts = { PageStatus.Read, PageStatus.Pending } };
        WebSearchResult[] found = [new(1, Url, "a", null), new(2, "https://other.example.org/b", "b", null), new(3, "https://news.example.com/c", "c", null)];

        var kept = new KeptPages(pages, Options, new ManualTimeProvider(SearchedAt));
        var results = await kept.SubmitAsync(kept.Filter([(1, found)]), TestContext.Current.CancellationToken);

        var submit = Assert.Single(pages.Submits);
        Assert.Equal([Url, "https://news.example.com/c"], submit.Urls);
        Assert.True(submit.Transient);
        Assert.Equal([("KEPT", "READ"), ("NOT_ALLOWED", null), ("KEPT", "PENDING")],
            results.Select(r => (EnumCodes.Code(r.Outcome), r.PageStatus is { } s ? EnumCodes.Code(s) : null)));
    }

    // A failed release is logged by the search id and the exception's type and neither fails nor retries the run.
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "InvalidOperationException")]
    public async Task A_failing_release_is_told_by_its_exception_type_and_not_thrown(bool fails, string? told)
    {
        var pages = new ScriptedPages { ReleaseFailure = fails ? new InvalidOperationException("down") : null };
        var tells = new List<(SearchId, string)>();
        var kept = new KeptPages(pages, Options, new ManualTimeProvider(SearchedAt), (id, type) => tells.Add((id, type)));

        await kept.ReleaseAsync(new SearchId("s1"), Run().Results!, TestContext.Current.CancellationToken);

        Assert.Equal([PageId.Of(Url)], Assert.Single(pages.Releases));
        List<(SearchId, string)> expected = told is null ? [] : [(new SearchId("s1"), told)];
        Assert.Equal(expected, tells);
    }
}
