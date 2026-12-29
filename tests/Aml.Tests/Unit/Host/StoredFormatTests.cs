using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(AmlJson))]
public sealed class StoredFormatTests
{
    private const string P1 = "1111111111111111111111111111111111111111111111111111111111111111", P2 = "2222222222222222222222222222222222222222222222222222222222222222";

    [Theory]
    [InlineData(typeof(PageJob), $$"""{"documentId":"{{P1}}","url":"https://example.test/a"}""")]
    [InlineData(typeof(SearchJob), """{"searchId":"s1"}""")]
    [InlineData(typeof(CaseWorkflowJob), """{"caseId":"c1","revision":2}""")]
    [InlineData(typeof(CaseAnalysisRequest), """{"caseId":"c1","sent":{"files":{"a.txt":"QQ=="},"searchList":true,"pageUrls":["https://example.test/a"]}}""")]
    [InlineData(typeof(CaseAnalysisRequest), """{"caseId":"c1"}""")]
    public void A_stored_job_payload_reads_back_and_writes_the_same_bytes(Type type, string payload) =>
        Assert.Equal(payload, JsonSerializer.Serialize(JsonSerializer.Deserialize(payload, type, AmlJson.Options), type, AmlJson.Options));

    [Fact]
    public void A_stored_documents_file_of_a_Case_reads_back_and_writes_the_same_bytes()
    {
        const string file = $$"""[{"documentId":"{{P1}}","status":"PENDING","askedAt":"2026-12-01T00:00:00+00:00"},{"documentId":"{{P2}}","status":"READ"}]""";
        var documents = CaseFiles.RequestedDocuments.Read(file);
        Assert.Equal([new RequestedDocument(DocumentId.Parse(P1), DocumentStatus.Pending, AskedAt: new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)), new RequestedDocument(DocumentId.Parse(P2), DocumentStatus.Read)], documents);
        Assert.Equal(file, CaseFiles.RequestedDocuments.Write(documents));
    }
}
