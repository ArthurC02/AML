using System.Net;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Search.Platform;

namespace Aml.Tests.Architecture.Search;

/// <summary>
/// The bank side's client of searchWeb (platform-contract.md) on failure: each status mapped to its failure class, and
/// an answer that is not JSON or an unreachable platform the platform unavailable.
/// </summary>
[Architecture(typeof(PlatformWebSearch))]
public class PlatformWebSearchFailureTests
{
    private const string Query = "\"司徒標記\" (詐欺 OR 洗錢)";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);

    private static PlatformWebSearch Client(PlatformStub platform, Action<int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), observe);

    // The failure classes of every platform call (PlatformCall): unavailable is retried by the SEARCH_WEB job, a refusal is a
    // defect dead-lettered at once; the platform's 503 SEARCH_UNAVAILABLE and 501 SEARCH_NOT_CONFIGURED are unavailable, its 422
    // SEARCH_REJECTED a refusal; its 424 SEARCH_PROVIDER_FAULT the provider's fault, as in the one-application mode, its body not
    // read; a 2xx other than 200 is not the contract's.
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(PlatformUnavailableException), "The platform answered 503.")]
    [InlineData(HttpStatusCode.NotImplemented, typeof(PlatformUnavailableException), "The platform answered 501.")]
    [InlineData(HttpStatusCode.InternalServerError, typeof(PlatformUnavailableException), "The platform answered 500.")]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(PlatformUnavailableException), "The platform answered 429.")]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(PlatformUnavailableException), "The platform answered 408.")]
    [InlineData(HttpStatusCode.UnprocessableEntity, typeof(PlatformRequestRejectedException), "The platform refused the request with 422.")]
    [InlineData(HttpStatusCode.BadRequest, typeof(PlatformRequestRejectedException), "The platform refused the request with 400.")]
    [InlineData(HttpStatusCode.TemporaryRedirect, typeof(PlatformRequestRejectedException), "The platform refused the request with 307.")]
    [InlineData(HttpStatusCode.FailedDependency, typeof(WebSearchProviderFaultException), "The platform's search provider refused the platform's request (424).")]
    [InlineData(HttpStatusCode.Accepted, typeof(InvalidDataException), "The platform answered searchWeb with 202; the contract answers 200.")]
    public async Task Each_status_maps_to_its_failure_class(HttpStatusCode status, Type exception, string message)
    {
        var e = await Assert.ThrowsAnyAsync<Exception>(() => Client(PlatformStub.Replying(status, """{"type":"/api/codes/SEARCH_UNAVAILABLE"}""", "application/problem+json"))
            .SearchAsync(Query, 10, TestContext.Current.CancellationToken));

        Assert.Equal((exception, message), (e.GetType(), e.Message));
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_and_an_unreachable_platform_are_the_platform_unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.SearchAsync(Query, 10, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).",
            (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SearchAsync(Query, 10, ct))).Message);
    }
}
