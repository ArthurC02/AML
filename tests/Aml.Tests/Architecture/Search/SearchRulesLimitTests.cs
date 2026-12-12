using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// The grounding search's caps and settings (external-sources.md#grounding-search-source-3): a result's URL and title
/// capped, never inside a surrogate pair, and the settings at their valid bounds start, the others stop the start.
/// </summary>
[Architecture(typeof(SearchFilter), typeof(SearchOptions))]
public class SearchRulesLimitTests
{
    // The provider's text is capped where it is stored and returned: a URL over 2,048 characters is refused and kept cut to
    // 2,048; a title is kept to 300.
    [Fact]
    public void A_result_s_url_and_title_are_capped()
    {
        var url = "https://news.example.com/" + new string('a', 3000);
        var result = Assert.Single(SearchFilter.Filter([(1, [new WebSearchResult(1, url, new string('題', 400), null)])], ["news.example.com"]));
        Assert.Equal(("URL_REFUSED", "over 2048 characters", url[..2048], 300), (EnumCodes.Code(result.Outcome), result.Rule, result.Url, result.Title!.Length));
    }

    // A cap never cuts a surrogate pair in two: the pair straddling it is left out whole.
    [Fact]
    public void A_cap_falling_inside_a_surrogate_pair_keeps_the_pair_out()
    {
        const string pair = "\U00020000";
        var url = "https://news.example.com/" + new string('a', 2047 - 25) + pair + "b";
        var result = Assert.Single(SearchFilter.Filter([(1, [new WebSearchResult(1, url, new string('t', 299) + pair + "u", null)])], ["news.example.com"]));
        Assert.Equal((url[..2047], new string('t', 299)), (result.Url, result.Title));
    }

    // The page wait: 0 to half of Batch:Timeout (2 min here: 60 s).
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void Settings_at_their_valid_bounds_start(double pageWaitSeconds)
    {
        new SearchOptions { MaxQueries = 0, AllowedHosts = [], PageWait = TimeSpan.FromSeconds(pageWaitSeconds) }.Validate(TimeSpan.FromMinutes(2));
        Assert.Empty(new SearchOptions { MaxQueries = 0, AllowedHosts = [] }.Entries());
    }

    // The page wait above half of Batch:Timeout (61 s of 2 min), or above 300 s (301 s of 20 min), or not whole seconds (1.5 s)
    // stops the start; 300 s of 20 min does not. With a wait, more queries than one wait's pages hold (51 × 10 results > 500,
    // IReceivedPages.MaxWaitedPageIds) stops it; 50 does not, nor 51 with no wait.
    [Theory]
    [InlineData(-1, 60, "x.example.com", 30, 2, true)]
    [InlineData(4, 0, "x.example.com", 30, 2, true)]
    [InlineData(4, 60, "x.example.com/a", 30, 2, true)]
    [InlineData(4, 60, "x.example.com", -1, 2, true)]
    [InlineData(4, 60, "x.example.com", 61, 2, true)]
    [InlineData(4, 60, "x.example.com", 301, 20, true)]
    [InlineData(4, 60, "x.example.com", 300, 20, false)]
    [InlineData(4, 60, "x.example.com", 1.5, 2, true)]
    [InlineData(51, 60, "x.example.com", 30, 2, true)]
    [InlineData(50, 60, "x.example.com", 30, 2, false)]
    [InlineData(51, 60, "x.example.com", 0, 2, false)]
    public void Settings_that_cannot_work_stop_the_start(int maxQueries, double waitMinutes, string host, double pageWaitSeconds, double batchMinutes, bool stops)
    {
        var options = new SearchOptions
        {
            MaxQueries = maxQueries,
            MaxWait = TimeSpan.FromMinutes(waitMinutes),
            AllowedHosts = [host],
            PageWait = TimeSpan.FromSeconds(pageWaitSeconds),
        };

        var e = Record.Exception(() => options.Validate(TimeSpan.FromMinutes(batchMinutes)));

        Assert.Equal(stops, e is InvalidOperationException);
    }
}
