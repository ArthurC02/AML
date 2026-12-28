using System.Diagnostics;
using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformDocuments))]
public class PlatformDocumentsTests
{
    [Fact]
    public async Task ReadUrls_posts_only_the_urls_without_trace_context_and_a_pending_document_s_receipt_comes_back()
    {
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Receipts(Pending));
        using var source = new ActivitySource("platform-documents-test");
        using var listener = new StoppedActivities(source.Name);
        using var activity = source.StartActivity("submit")!;
        activity.SetBaggage("aml.case_id", "c-1");

        var client = Client(platform, observe: (operation, status, _) => observed.Add((operation, status)));
        var document = Assert.Single(await client.SubmitAsync([Url], TestContext.Current.CancellationToken));

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal("""{"urls":["https://news.example.test/case/7"]}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(new DocumentReceipt(Id, Url, DocumentStatus.Pending, T0), document);
        Assert.Equal([("readUrls", (int?)200)], observed);
    }

    [Theory]
    [InlineData("READ", null)]
    [InlineData("REFUSED", "ROBOTS_DISALLOWED")]
    public async Task ReadUrls_answered_with_a_settled_document_s_receipt_is_the_receipt_as_stored(string status, string? problem)
    {
        var receipt = NotRead(status).With("requestedAt", "\"2026-12-04T00:00:00+00:00\"").With("problem", problem is null ? null : $"\"{problem}\"");

        var document = await Client(PlatformStub.Replying(HttpStatusCode.OK, Receipts(receipt.ToJsonString()))).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(new DocumentReceipt(Id, Url, Enum.Parse<DocumentStatus>(status, ignoreCase: true), T0.AddDays(-1), problem, T0), document);
    }

    [Theory]
    [InlineData(HttpStatusCode.Accepted, "page", "The platform answered with 202; the contract answers 200.")]
    [InlineData(HttpStatusCode.OK, "two", "The platform answered readUrls for another number of documents than asked.")]
    [InlineData(HttpStatusCode.OK, "rule", "The platform answered a rule for a URL sent canonical.")]
    [InlineData(HttpStatusCode.OK, "null", "The platform's readUrls answer holds no valid value at $.documents[0].")]
    [InlineData(HttpStatusCode.OK, "other", "The platform answered with another document than the one asked for.")]
    [InlineData(HttpStatusCode.OK, "url", "The platform's document lacks a valid url.")]
    [InlineData(HttpStatusCode.OK, "fetched", "The platform's document lacks a valid fetchedAt.")]
    [InlineData(HttpStatusCode.OK, "problem", "The platform's document lacks a valid problem.")]
    [InlineData(HttpStatusCode.OK, "text", "The platform's readUrls answer holds no valid value at $.documents[0].receipt.text.")]
    public async Task A_readUrls_answer_not_the_contract_s_is_refused(HttpStatusCode status, string entries, string message)
    {
        var body = entries switch
        {
            "page" => Receipts(Pending),
            "two" => Receipts(Pending, Pending),
            "rule" => """{"schemaVersion":2,"documents":[{"rule":"not http or https"}]}""",
            "null" => """{"schemaVersion":2,"documents":[null]}""",
            "other" => Receipts(Pending.Replace(Id.ToString(), new string('f', 64), StringComparison.Ordinal)),
            "url" => Receipts(Pending.Replace("case/7", "case/8", StringComparison.Ordinal)),
            "fetched" => Receipts(Pending.Replace("PENDING", "READ", StringComparison.Ordinal)),
            "problem" => Receipts(Pending.Replace("\"PENDING\"", "\"FAILED\",\"fetchedAt\":\"2026-12-05T00:00:00+00:00\"", StringComparison.Ordinal)),
            _ => Receipts(Pending.Replace("}", ",\"text\":\"被告張文華\"}", StringComparison.Ordinal)),
        };

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(status, body)).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_read_document_is_asked_for_by_its_id_in_the_path_then_with_its_text_by_getDocuments()
    {
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Document(Id, ReadDocuments.Rich().ToJsonString());

        var document = await Client(platform, observe: (operation, status, _) => observed.Add((operation, status))).GetAsync(Id, TestContext.Current.CancellationToken);

        Assert.Equal([(HttpMethod.Get, $"http://platform.test/v1/documents/{Id}", ""),
            (HttpMethod.Post, "http://platform.test/v1/documents/lookup", $$"""{"documentIds":["{{Id}}"],"includeText":true}""")],
            platform.Sent.Select(s => (s.Request.Method, s.Request.RequestUri!.AbsoluteUri, s.Body)));
        Assert.All(platform.Sent, s => Assert.Equal(["Accept"], s.Request.Headers.Select(h => h.Key)));
        Assert.Equal((DocumentStatus.Read, ReadDocuments.Text), (document!.Status, document.Text));
        Assert.Equal([("getDocument", (int?)200), ("getDocuments", (int?)200)], observed);
    }

    [Fact]
    public async Task A_document_still_pending_is_one_getDocument_request()
    {
        var platform = PlatformStub.Document(Id, Pending);

        var document = await Client(platform).GetAsync(Id, TestContext.Current.CancellationToken);

        Assert.Equal((DocumentStatus.Pending, HttpMethod.Get), (document!.Status, Assert.Single(platform.Sent).Request.Method));
    }

    [Fact]
    public async Task GetDocument_answered_404_is_no_such_document()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.NotFound, """{"type":"/api/v1/codes/NOT_FOUND"}""", "application/problem+json");

        Assert.Null(await Client(platform).GetAsync(Id, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"schemaVersion":3,"document":{}}""", "schemaVersion 3")]
    [InlineData("""{"schemaVersion":1,"document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":"2","document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":2}""", "no valid value at $.")]
    [InlineData("""{"schemaVersion":2,"document":{"url":"x"}}""", "no valid value at $.document.")]
    [InlineData("""{"schemaVersion":2,"document":{"documentId":"QZMARK7","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "no valid value at $.document.documentId.")]
    [InlineData("""{"schemaVersion":2,"document":{"documentId":"ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another document than the one asked for")]
    public async Task An_answer_of_another_schema_or_document_is_refused(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).GetAsync(Id, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }
}
