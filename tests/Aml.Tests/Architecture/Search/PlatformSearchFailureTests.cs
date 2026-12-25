using System.Net;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Search.Platform;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// The client of the Grounding Search over HTTP (platform-contract.md) on failure: each status mapped to its failure class, and
/// an answer that is not JSON, cut in its head line or never come the platform unavailable.
/// </summary>
[Architecture(typeof(PlatformSearch))]
public class PlatformSearchFailureTests
{
    private const string Query = "\"司徒標記\" (詐欺 OR 洗錢)";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);

    private static PlatformSearch Client(PlatformStub platform) =>
        new(PlatformStub.Client(platform), PlatformSearch.Contract, TimeSpan.FromSeconds(120), new ManualTimeProvider(T0));

    // The provider's failures are those of the one-application mode, by the status the platform gives each: unavailable is retried
    // by the SEARCH_WEB job, the query refused and this host refused dead-lettered at once. Of a 503 only the one that says
    // SEARCH_UNAVAILABLE is the provider's; every other failure is a platform call's (PlatformCall); a 2xx other than 200 is not
    // the contract's.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "SEARCH_UNAVAILABLE", typeof(WebSearchUnavailableException), "The platform's search provider could not answer now (503).")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "PLATFORM_UNAVAILABLE", typeof(PlatformUnavailableException), "The platform answered 503.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "SEARCH_REJECTED", typeof(WebSearchRejectedException), "The platform's search provider refused the query (422).")]
    [InlineData(HttpStatusCode.FailedDependency, "SEARCH_PROVIDER_FAULT", typeof(WebSearchProviderFaultException), "The platform's search provider refused the platform's request (424).")]
    [InlineData(HttpStatusCode.NotImplemented, "SEARCH_NOT_CONFIGURED", typeof(PlatformUnavailableException), "The platform answered 501.")]
    [InlineData(HttpStatusCode.InternalServerError, "INTERNAL", typeof(PlatformUnavailableException), "The platform answered 500.")]
    [InlineData(HttpStatusCode.TooManyRequests, "", typeof(PlatformUnavailableException), "The platform answered 429.")]
    [InlineData(HttpStatusCode.RequestTimeout, "", typeof(PlatformUnavailableException), "The platform answered 408.")]
    [InlineData(HttpStatusCode.BadRequest, "INVALID_REQUEST", typeof(PlatformRequestRejectedException), "The platform refused the request with 400.")]
    [InlineData(HttpStatusCode.Unauthorized, "", typeof(PlatformUnavailableException), "The platform refused this host's identity with 401.")]
    [InlineData(HttpStatusCode.Forbidden, "", typeof(PlatformUnavailableException), "The platform refused this host's identity with 403.")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "", typeof(PlatformRequestRejectedException), "The platform refused the request with 307.")]
    [InlineData(HttpStatusCode.Accepted, "", typeof(InvalidDataException), "The platform answered searchWeb with 202; the contract answers 200.")]
    public async Task Each_status_maps_to_its_failure_class(HttpStatusCode status, string code, Type exception, string message)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => Client(PlatformStub.Replying(status, $$"""{"type":"/api/v1/codes/{{code}}"}""", "application/problem+json"))
            .SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal((exception, message), (e.GetType(), e.Message));
    }

    [Fact]
    public async Task An_answer_not_JSON_cut_in_its_head_line_or_never_come_is_the_platform_unavailable()
    {
        async Task<string> MessageAsync(PlatformStub platform) =>
            (await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).SearchAsync(Query, 10, TestContext.Current.CancellationToken))).Message;

        Assert.EndsWith("the answer is not JSON.", await MessageAsync(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html")), StringComparison.Ordinal);
        Assert.EndsWith("the answer does not parse as JSON.", await MessageAsync(PlatformStub.Replying(HttpStatusCode.OK, """{"schemaVersion":1,"resu""", "application/x-ndjson")), StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).",
            await MessageAsync(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"))));
    }
}
