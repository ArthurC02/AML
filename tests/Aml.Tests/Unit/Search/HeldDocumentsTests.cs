using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Search;

[Unit(typeof(HeldDocuments))]
public class HeldDocumentsTests
{
    private static readonly DateTimeOffset SearchedAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://news.example.com/a";

    private static SearchRun Run() => new(new SearchId("s1"), new CaseId("c1"), SearchRunStatus.Waiting, null, new JobId("j1"), new BatchId("b1"), SearchedAt, SearchedAt: SearchedAt,
        Results: [new SearchResult(1, 1, Url, "t", SearchResultOutcome.Allowed, DocumentId: DocumentId.Of(Url)), new SearchResult(1, 2, "https://other.example.org/b", "u", SearchResultOutcome.NotAllowed)],
        AllowedHosts: ["news.example.com"]);

    [Theory]
    [InlineData("READ", "https://news.example.com/a", "READ", "PINNED", 1)]
    [InlineData("READ", "https://other.example.org/b", "READ", "PAGE_OFF_ALLOWLIST", 0)]
    [InlineData("REFUSED", "https://news.example.com/a", "REFUSED", "DOCUMENT_NOT_READ", 0)]
    [InlineData("GONE", null, null, "DOCUMENT_NOT_READ", 0)]
    public async Task A_kept_document_is_settled_by_the_gate_and_one_gone_is_told_as_not_read(string document, string? finalUrl, string? status, string use, int pinned)
    {
        var documents = new ScriptedDocuments();
        if (document != "GONE") documents.Documents[DocumentId.Of(Url)] = new DocumentRecord(DocumentId.Of(Url), Url, EnumCodes.ParseCode<DocumentStatus>(document), SearchedAt, FinalUrl: finalUrl, FetchedAt: SearchedAt);
        var kept = new HeldDocuments(documents, new SearchOptions(), new ManualTimeProvider(SearchedAt.AddMinutes(1)));

        var settled = await kept.SettleAsync(Run(), TestContext.Current.CancellationToken);

        var result = settled.Run.Results![0];
        Assert.Equal((status, use, pinned), (result.DocumentStatus is { } s ? EnumCodes.Code(s) : null, EnumCodes.Code(result.Use!.Value), settled.Pinned.Count));
        Assert.Equal(Run().Results![1], settled.Run.Results[1]);
    }
}
