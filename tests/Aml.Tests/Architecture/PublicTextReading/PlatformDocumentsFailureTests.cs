using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsFailureTests
{
    private static async Task FailsAsync<T>(PlatformStub platform, string operation, string message) where T : Exception
    {
        var (client, ct) = (Client(platform), TestContext.Current.CancellationToken);
        Func<Task> ask = operation switch
        {
            "getDocument" => () => client.GetAsync(Id, ct),
            "getDocuments" => async () => await client.GetAllAsync([Id], TimeSpan.Zero, ct).ToListAsync(ct),
            _ => () => client.SubmitOneAsync(Url, transient: false, ct),
        };
        Assert.EndsWith(message, (await Assert.ThrowsAsync<T>(ask)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_read_document_whose_text_is_over_what_readText_reads_refuses_the_answer()
    {
        Assert.Equal(DocumentStatus.Read, (await GetAsync(ReadDocuments.Plain(new string('字', ReadTextItem.MaxTextLength))))!.Status);
        await RefusedAsync(ReadDocuments.Plain(new string('字', ReadTextItem.MaxTextLength + 1)), "$.document.text");
    }

    [Fact]
    public Task A_document_queued_again_between_its_status_and_its_text_is_the_platform_unavailable() =>
        FailsAsync<PlatformUnavailableException>(new PlatformStub(r => r.Method == HttpMethod.Post ? Streamed(End(Id.ToString()))
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"schemaVersion":2,"document":{{ReadDocuments.Plain().ToJsonString()}}}""", System.Text.Encoding.UTF8, "application/json") }),
            "getDocument", "");

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "getDocuments", "The platform refused this host's identity with 401.")]
    [InlineData(HttpStatusCode.Forbidden, "getDocuments", "The platform refused this host's identity with 403.")]
    [InlineData(HttpStatusCode.InternalServerError, "readUrls", "The platform answered 500.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "getDocument", "The platform answered 503.")]
    public Task A_refused_identity_or_a_server_error_is_the_platform_unavailable(HttpStatusCode status, string operation, string message) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(status), operation, message);

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "readUrls")]
    [InlineData(HttpStatusCode.NotFound, "readUrls")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "getDocument")]
    public Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrls_is_one(HttpStatusCode status, string operation) =>
        FailsAsync<PlatformRequestRejectedException>(PlatformStub.Replying(status), operation, $"The platform refused the request with {(int)status}.");

    [Theory]
    [InlineData("getDocument", "<html>Proxy</html>", "text/html", "the answer is not application/json.")]
    [InlineData("getDocuments", """{"schemaVersion":2,"end":true,"complete":true,"pending":[]}""", "application/json", "Something other than the platform answered: the answer is not application/x-ndjson.")]
    public Task An_answer_of_another_media_type_is_the_platform_unavailable(string operation, string body, string mediaType, string message) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(HttpStatusCode.OK, body, mediaType), operation, message);

    [Fact]
    public Task An_unreachable_platform_is_the_platform_unavailable() =>
        FailsAsync<PlatformUnavailableException>(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")), "readUrls",
            "The platform could not be reached (ConnectionError).");
}
