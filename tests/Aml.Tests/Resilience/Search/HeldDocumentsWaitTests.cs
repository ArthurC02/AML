using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Resilience.Search;

[Resilience(typeof(HeldDocuments))]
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
        var run = new SearchRun(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), SearchedAt, SearchedAt: SearchedAt,
            Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Allowed, DocumentId: id), new SearchResult(1, 2, Gone, "g", SearchResultOutcome.Allowed, DocumentId: DocumentId.Of(Gone))],
            AllowedHosts: ["news.example.com"]);
        var kept = new HeldDocuments(documents, new SearchOptions(), new ManualTimeProvider(SearchedAt.AddMinutes(minutesAfterSearch)));

        var settle = kept.SettleAsync(run, TestContext.Current.CancellationToken);

        if (use is null) Assert.Equal(HeldDocuments.DocumentsPending, (await Assert.ThrowsAsync<DocumentsPendingException>(() => settle)).Message);
        else Assert.Equal([(DocumentStatus.Pending, use), (null, "DOCUMENT_NOT_READ")], (await settle).Run.Results!.Select(r => (r.DocumentStatus, EnumCodes.Code(r.Use!.Value))));
        if (use is not null) Assert.Equal(2, (await settle).Run.DocumentsNotRead);
        Assert.Equal([TimeSpan.FromSeconds(waitSeconds)], documents.Waits);
    }
}
