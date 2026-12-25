using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsFailureTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly DocumentId DocumentId = DocumentId.Of(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"end":true,"complete":{{(pending.Length == 0 ? "true" : "false")}},"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    private static string ReadDocument(string text) =>
        System.Text.Json.JsonSerializer.Serialize(new DocumentRecord(DocumentId, Url, DocumentStatus.Read, T0, FetchedAt: T0, ContentHash: new('a', 64), Text: text,
            Persons: [], OtherEvents: [], PublishedOnSource: PublicationSource.Missing), AmlJson.Options);

    [Fact]
    public async Task A_read_document_whose_text_is_over_what_readText_reads_refuses_the_answer()
    {
        Task<DocumentRecord?> Get(int length) => Client(PlatformStub.Document(DocumentId, ReadDocument(new string('字', length)))).GetAsync(DocumentId, TestContext.Current.CancellationToken);

        Assert.Equal(DocumentStatus.Read, (await Get(ReadTextItem.MaxTextLength))!.Status);
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Get(ReadTextItem.MaxTextLength + 1));

        Assert.Contains("$.document.text", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_queued_again_between_its_status_and_its_text_is_the_platform_unavailable()
    {
        var document = ReadDocument("被告張文華涉嫌詐欺。");
        var platform = new PlatformStub(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = r.Method == HttpMethod.Get ? new StringContent($$"""{"schemaVersion":2,"document":{{document}}}""", System.Text.Encoding.UTF8, "application/json")
                : new StringContent(End(DocumentId.ToString()) + "\n", System.Text.Encoding.UTF8, GetDocumentsRequest.MediaType),
        });

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).GetAsync(DocumentId, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_getDocuments_that_refuses_this_host_s_identity_is_unavailability(HttpStatusCode status)
    {
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () => await Client(PlatformStub.Replying(status)).GetAllAsync([DocumentId], TimeSpan.Zero, ct).ToListAsync(ct));

        Assert.Equal($"The platform refused this host's identity with {(int)status}.", e.Message);
    }

    [Fact]
    public async Task A_getDocuments_answer_that_is_not_ndjson_is_unavailability()
    {
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () =>
            await Client(PlatformStub.Replying(HttpStatusCode.OK, End(), "application/json")).GetAllAsync([DocumentId], TimeSpan.Zero, ct).ToListAsync(ct));

        Assert.Equal("Something other than the platform answered: the answer is not application/x-ndjson.", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, false, "The platform answered 500.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, true, "The platform answered 503.")]
    public async Task A_server_error_is_the_platform_unavailable_on_both_operations(HttpStatusCode status, bool get, string message)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => get ? client.GetAsync(DocumentId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable_and_an_unreachable_platform_too()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.GetAsync(DocumentId, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SubmitOneAsync(Url, transient: false, ct))).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.TemporaryRedirect, true)]
    public async Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrls_is_one(HttpStatusCode status, bool get)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => get ? client.GetAsync(DocumentId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }
}
