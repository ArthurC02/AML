using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Resilience.Search;

[Resilience(typeof(SearchFilter), typeof(SearchOptions), typeof(GroundingSearch))]
public class SearchRulesLimitTests
{
    private static SearchResult Recorded(string url, string title) =>
        Assert.Single(SearchFilter.Joined([], 1, SearchFilter.Judge([new WebSearchResult(1, url, title)], ["news.example.com"])));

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
    public void A_host_whose_runs_could_outlast_their_documents_does_not_start(double waitMinutes, int timeoutSeconds, int leaseSeconds, int attempts, int releases,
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

        Assert.Equal((TimeSpan.FromMinutes(120), starts), (DocumentReceiver.TransientFor, refused is null));
        if (!starts) Assert.Contains("Search:MaxWaitMinutes, Batch:Timeout, Batch:Lease, Batch:MaxAttempts, Batch:MaxReleases, Batch:RetryDelay or Batch:PollInterval",
            Assert.IsType<InvalidOperationException>(refused).Message, StringComparison.Ordinal);
        search.Validate(batch, searches: false);
    }
}
