using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

/// <summary>A submission failing after the provider has answered (external-sources.md#grounding-search-source-3): tried again briefly,
/// and the paid answer given all the same.</summary>
[Architecture(typeof(GroundingSearch))]
public class GroundingSearchSubmitTests
{
    private const string Url = "https://news.example.test/s/1";
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero));

    private sealed class Provider : IWebSearch
    {
        public int Asked { get; private set; }
        string IWebSearch.Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult(new WebSearchAnswer([new(1, Url, "標題", null), new(2, "https://blog.example.org/x", null, null)], "<div></div>"));
        }
    }

    /// <summary>Its first <paramref name="failures"/> submissions fail, or, when <paramref name="hangs"/>, never end by themselves.</summary>
    private sealed class Store(int failures, bool hangs = false) : IPageStore
    {
        private int _submitted;

        public async Task<IReadOnlyList<StoredPage>> SubmittedAsync(IReadOnlyList<PageId> pageIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
        {
            if (_submitted++ >= failures) return [];
            if (hangs) await Task.Delay(Timeout.Infinite, ct);
            throw new IOException("store");
        }

        public Task<IReadOnlyList<PageReceipt>> QueueAsync(IReadOnlyList<(PageReceipt Page, NewJob Job)> pages, bool transient, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<PageReceipt>>([.. pages.Select(p => p.Page)]);

        public Task<PageUnderJob?> GetAsync(PageId pageId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PageUnderJob>> GetAllAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PageReceipt>> GetReceiptsAsync(IReadOnlyList<PageId> pageIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<PageReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(PageUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
    }

    // Three submissions a second apart, within 10 seconds whatever each takes; the provider is asked once.
    [Theory]
    [InlineData(2, false, "KEPT", 2, 2)]
    [InlineData(3, false, "NOT_SUBMITTED", 3, 2)]
    [InlineData(3, true, "NOT_SUBMITTED", 3, 10)]
    public async Task A_submission_that_fails_is_tried_again_and_never_costs_the_answer(int failures, bool hangs, string outcome, int told, int seconds)
    {
        var provider = new Provider();
        var failed = new List<Exception>();
        var started = _clock.GetUtcNow();
        var search = new GroundingSearch(provider, new PageReceiver(new Store(failures, hangs), _clock), ["news.example.test"], _clock, failed.Add);

        var answer = await _clock.PassUntilAsync(search.SearchAsync("q", 10, TestContext.Current.CancellationToken), hangs ? 10 : 1);

        Assert.Equal([new(1, Url, "標題", null, Aml.Core.SharedKernel.EnumCodes.ParseCode<SearchResultOutcome>(outcome), outcome == "KEPT" ? PageId.Of(Url) : null),
            new FoundResult(2, "https://blog.example.org/x", null, null, SearchResultOutcome.NotAllowed)], answer.Results);
        Assert.Equal(("<div></div>", 1, told, TimeSpan.FromSeconds(seconds)), (answer.SearchSuggestions, provider.Asked, failed.Count, _clock.GetUtcNow() - started));
    }

    [Fact]
    public async Task A_caller_that_is_gone_ends_the_submission()
    {
        using var gone = new CancellationTokenSource();
        var search = new GroundingSearch(new Provider(), new PageReceiver(new Store(1, hangs: true), _clock), ["news.example.test"], _clock).SearchAsync("q", 10, gone.Token);

        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
    }
}
