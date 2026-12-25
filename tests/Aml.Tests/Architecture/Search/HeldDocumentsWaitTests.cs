using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Search;

[Architecture(typeof(HeldDocuments), typeof(SearchOptions))]
public class HeldDocumentsWaitTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a", Gone = "https://news.example.com/gone";

    [Theory]
    [InlineData(59, 30, null)]
    [InlineData(60, 0, "DOCUMENT_NOT_SETTLED")]
    public async Task A_pending_document_is_waited_for_until_MaxWait(int minutesAfterSearch, int waitSeconds, string? use)
    {
        var id = DocumentId.Of(Url);
        var documents = new ScriptedDocuments { Documents = { [id] = new DocumentRecord(id, Url, DocumentStatus.Pending, SearchedAt) } };
        var run = new SearchRun(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
            Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Allowed, DocumentId: id), new SearchResult(1, 2, Gone, "g", SearchResultOutcome.Allowed, DocumentId: DocumentId.Of(Gone))],
            AllowedHosts: ["news.example.com"]);
        var kept = new HeldDocuments(documents, new SearchOptions(), new ManualTimeProvider(SearchedAt.AddMinutes(minutesAfterSearch)));

        var settle = kept.SettleAsync(run, TestContext.Current.CancellationToken);

        if (use is null) Assert.Equal(HeldDocuments.DocumentsPending, (await Assert.ThrowsAsync<DocumentsPendingException>(() => settle)).Message);
        else Assert.Equal([(DocumentStatus.Pending, use), (null, "DOCUMENT_NOT_READ")], (await settle).Run.Results!.Select(r => (r.DocumentStatus, EnumCodes.Code(r.Use!.Value))));
        if (use is not null) Assert.Equal(2, (await settle).Run.DocumentsNotRead);
        Assert.Equal([TimeSpan.FromSeconds(waitSeconds)], documents.Waits);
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
