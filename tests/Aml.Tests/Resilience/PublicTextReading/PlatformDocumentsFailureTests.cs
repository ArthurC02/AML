using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(PlatformDocuments))]
public class PlatformDocumentsFailureTests
{
    private static async Task FailsAsync<T>(PlatformStub platform, string operation, string message) where T : Exception
    {
        var (client, ct) = (Client(platform), TestContext.Current.CancellationToken);
        Func<Task> ask = operation switch
        {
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

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "readUrls")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "getDocuments")]
    public Task A_server_error_is_the_platform_unavailable(HttpStatusCode status, string operation) =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(status), operation, $"The platform answered {(int)status}.");

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "readUrls")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "getDocuments")]
    public Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrls_is_one(HttpStatusCode status, string operation) =>
        FailsAsync<PlatformRequestRejectedException>(PlatformStub.Replying(status), operation, $"The platform refused the request with {(int)status}.");

    [Fact]
    public Task An_answer_of_another_media_type_is_the_platform_unavailable() =>
        FailsAsync<PlatformUnavailableException>(PlatformStub.Replying(HttpStatusCode.OK, """{"end":true,"complete":true,"pending":[]}"""), "getDocuments",
            "Something other than the platform answered: the answer is not application/x-ndjson.");

    [Fact]
    public Task An_unreachable_platform_is_the_platform_unavailable() =>
        FailsAsync<PlatformUnavailableException>(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")), "getDocuments",
            "The platform could not be reached (ConnectionError).");
}
