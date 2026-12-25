using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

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

    private sealed class Store(int failures, bool hangs = false) : IDocumentStore
    {
        private int _submitted;

        public async Task<IReadOnlyList<StoredDocument>> SubmittedAsync(IReadOnlyList<DocumentId> documentIds, bool transient, DateTimeOffset now, DateTimeOffset before, CancellationToken ct)
        {
            if (_submitted++ >= failures) return [];
            if (hangs) await Task.Delay(Timeout.Infinite, ct);
            throw new IOException("store");
        }

        public Task<IReadOnlyList<DocumentReceipt>> QueueAsync(IReadOnlyList<(DocumentReceipt Document, NewJob Job)> documents, bool transient, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DocumentReceipt>>([.. documents.Select(p => p.Document)]);

        public Task<DocumentUnderJob?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentUnderJob>> GetAllAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentReceipt>> GetReceiptsAsync(IReadOnlyList<DocumentId> documentIds, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> QueueStrandedAsync(DateTimeOffset before, Func<DocumentReceipt, NewJob> job, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SaveAsync(DocumentUnderJob stored, CancellationToken ct) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(2, false, "ALLOWED", 2, 2)]
    [InlineData(3, false, "NOT_SUBMITTED", 3, 2)]
    [InlineData(3, true, "NOT_SUBMITTED", 3, 10)]
    public async Task A_submission_that_fails_is_tried_again_and_never_costs_the_answer(int failures, bool hangs, string outcome, int told, int seconds)
    {
        var provider = new Provider();
        var failed = new List<Exception>();
        var started = _clock.GetUtcNow();
        var search = new GroundingSearch(provider, new DocumentReceiver(new Store(failures, hangs), _clock), ["news.example.test"], _clock, failed.Add);

        var answer = await _clock.PassUntilAsync(search.SearchAsync("q", 10, TestContext.Current.CancellationToken), hangs ? 10 : 1);

        Assert.Equal([new(1, Url, "標題", null, Aml.Core.SharedKernel.EnumCodes.ParseCode<SearchResultOutcome>(outcome), outcome == "ALLOWED" ? DocumentId.Of(Url) : null),
            new FoundResult(2, "https://blog.example.org/x", null, null, SearchResultOutcome.NotAllowed)], answer.Results);
        Assert.Equal(("<div></div>", 1, told, TimeSpan.FromSeconds(seconds)), (answer.SearchSuggestions, provider.Asked, failed.Count, _clock.GetUtcNow() - started));
    }

    [Fact]
    public async Task A_caller_that_is_gone_ends_the_submission()
    {
        using var gone = new CancellationTokenSource();
        var search = new GroundingSearch(new Provider(), new DocumentReceiver(new Store(1, hangs: true), _clock), ["news.example.test"], _clock).SearchAsync("q", 10, gone.Token);

        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
    }
}
