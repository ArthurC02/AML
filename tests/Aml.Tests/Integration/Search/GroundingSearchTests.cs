using Aml.Core.Search;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Integration.Search;

/// <summary>The one orchestration of a Grounding Search over a page store (external-sources.md#grounding-search-source-3): the
/// provider asked, the allowlist applied, the pages of the kept results submitted as transient. Invented queries.</summary>
[Integration(typeof(GroundingSearch))]
public sealed class GroundingSearchTests : IDisposable
{
    private const string Query = "\"司徒標記\" (詐欺 OR 洗錢)";
    private const string Kept = "https://news.example.test/s/1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Provider(IReadOnlyList<WebSearchResult> results) : IWebSearch
    {
        string IWebSearch.Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct) => Task.FromResult(new WebSearchAnswer(results, "<div></div>"));
    }

    private static GroundingSearch Search(PageStore store, params WebSearchResult[] results) =>
        new(new Provider(results), new PageReceiver(store, new ManualTimeProvider(T0)), ["news.example.test"], new ManualTimeProvider(T0));

    // Of six results asked for five: the page kept twice is one page, a host off the list and a link unresolved are none, and the
    // sixth is over what was asked for. Nothing of the query is stored.
    [Fact]
    public async Task The_kept_results_pages_alone_are_submitted_transient_and_nothing_of_the_query_is_stored()
    {
        var store = new PageStore(_db.Db);

        var answer = await Search(store, new(1, Kept, "標題", "摘要"), new(2, "https://blog.example.org/x", null, null), new(3, Kept + "#top", null, null),
            new(4, null, null, null, "UNREACHABLE"), new(5, "https://news.example.test/s/2", null, null), new(6, "https://news.example.test/s/3", null, null)).SearchAsync(Query, 5, Ct);

        Assert.Equal([SearchResultOutcome.Kept, SearchResultOutcome.NotAllowed, SearchResultOutcome.DuplicateUrl, SearchResultOutcome.LinkUnresolved, SearchResultOutcome.Kept], answer.Results.Select(r => r.Outcome));
        Assert.Equal(("news.example.test", "<div></div>"), (Assert.Single(answer.AllowedHosts), answer.SearchSuggestions));
        await using var c = await _db.Db.OpenAsync(Ct);
        Assert.Equal([(Kept, "PENDING", 1L), ("https://news.example.test/s/2", "PENDING", 1L)],
            await c.QueryAsync<(string, string, long)>("SELECT canonical_url, status, transient FROM web_page ORDER BY canonical_url"));
        var stored = (await c.QueryAsync("SELECT * FROM web_page")).Concat(await c.QueryAsync("SELECT * FROM job")).SelectMany(r => (IDictionary<string, object>)r).Select(v => $"{v.Value}");
        Assert.DoesNotContain(stored, v => v.Contains("司徒標記", StringComparison.Ordinal) || v.Contains("詐欺", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_page_already_kept_stays_kept_and_is_answered_as_it_is()
    {
        var store = new PageStore(_db.Db);
        await new PageReceiver(store, new ManualTimeProvider(T0)).SubmitAsync([Kept], Ct);

        var answer = await Search(store, new WebSearchResult(1, Kept, null, null)).SearchAsync(Query, 10, Ct);

        Assert.Equal(PageId.Of(Kept), Assert.Single(answer.Results).PageId);
        await using var c = await _db.Db.OpenAsync(Ct);
        Assert.Equal((1L, 0L), await c.QuerySingleAsync<(long, long)>("SELECT COUNT(*), SUM(transient) FROM web_page"));
    }
}
