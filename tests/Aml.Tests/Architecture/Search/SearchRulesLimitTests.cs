using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Jobs;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

[Architecture(typeof(SearchFilter), typeof(SearchOptions), typeof(GroundingSearch))]
public class SearchRulesLimitTests
{
    private static SearchResult Recorded(string url, string title) =>
        Assert.Single(SearchFilter.Joined([], 1, SearchFilter.Judge([new WebSearchResult(1, url, title, null)], ["news.example.com"])));

    [Fact]
    public void A_result_s_url_is_refused_past_the_cap_and_both_are_cut()
    {
        var url = "https://news.example.com/" + new string('a', 3000);
        var result = Recorded(url, new string('題', 400));
        Assert.Equal(("URL_REFUSED", "over 2048 characters", url[..2048], 300), (EnumCodes.Code(result.Outcome), result.Rule, result.Url, result.Title!.Length));
    }

    [Fact]
    public void A_cap_falling_inside_a_surrogate_pair_keeps_the_pair_out()
    {
        const string pair = "\U00020000";
        var url = "https://news.example.com/" + new string('a', 2047 - 25) + pair + "b";
        var result = Recorded(url, new string('t', 299) + pair + "u");
        Assert.Equal((url[..2047], new string('t', 299)), (result.Url, result.Title));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void Settings_at_their_valid_bounds_start(double documentWaitSeconds) =>
        new SearchOptions { MaxQueries = 0, DocumentWait = TimeSpan.FromSeconds(documentWaitSeconds) }.Validate(new BatchOptions(), searches: true);

    [Fact]
    public void An_allowlist_entry_that_is_no_host_name_stops_the_start()
    {
        Assert.Throws<InvalidOperationException>(() => GroundingSearch.Hosts(["news.example.com", "x.example.com/a"]));
        Assert.Equal([".example.com", "news.example.com"], GroundingSearch.Hosts([".Example.com", "news.example.com."]));
        Assert.Empty(GroundingSearch.Hosts([]));
    }

    [Theory]
    [InlineData(-1, 60, 30, 2, true)]
    [InlineData(4, 0, 30, 2, true)]
    [InlineData(4, 60, -1, 2, true)]
    [InlineData(4, 60, 61, 2, true)]
    [InlineData(4, 60, 301, 20, true)]
    [InlineData(4, 60, 300, 20, false)]
    [InlineData(4, 60, 1.5, 2, true)]
    [InlineData(51, 60, 30, 2, true)]
    [InlineData(50, 60, 30, 2, false)]
    [InlineData(51, 60, 0, 2, false)]
    public void Settings_that_cannot_work_stop_the_start(int maxQueries, double waitMinutes, double documentWaitSeconds, double batchMinutes, bool stops)
    {
        var options = new SearchOptions
        {
            MaxQueries = maxQueries,
            MaxWait = TimeSpan.FromMinutes(waitMinutes),
            DocumentWait = TimeSpan.FromSeconds(documentWaitSeconds),
        };

        var e = Record.Exception(() => options.Validate(new BatchOptions { Timeout = TimeSpan.FromMinutes(batchMinutes) }, searches: false));

        Assert.Equal(stops, e is InvalidOperationException);
    }
}
