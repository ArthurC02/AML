using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;
using Aml.Services.Jobs;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Platform.Roles;

/// <summary>What evidence-api asks of search, by the ports the one process composes in process (platform-contract.md#three-services). A
/// body can hold a customer's name: nothing of it is logged.</summary>
public static partial class SearchClients
{
    public const string HttpClientName = "aml-search";

    public static void AddSearchClients(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        PlatformRole.Require(configuration, "Platform:SearchUrl");
        PlatformRole.Require(configuration, "Platform:Audience");
        // Its default, Batch:Timeout, is above the bank host's own limit (deploy/cloud/bank-api.tf).
        PlatformRole.Require(configuration, "Platform:TimeoutSeconds");
        var timeout = configuration.PlatformCallTimeout(batchOptions);
        services.AddHttpContextAccessor();
        services.AddPlatformClient(configuration, HttpClientName, "SearchUrl").AddHttpMessageHandler(sp => new CallersRequestId(sp.GetRequiredService<IHttpContextAccessor>()));
        services.AddSingleton<IPageSubmission>(sp => new PlatformSubmission(Client(sp), PlatformSubmission.Internal, timeout, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IGroundingSearch>(sp => new PlatformSearch(Client(sp), PlatformSearch.Internal, timeout, sp.GetRequiredService<TimeProvider>()));
        services.AddExceptionHandler<SearchUnavailable>();
    }

    private static HttpClient Client(IServiceProvider services) => services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);

    /// <summary>One request id joins the lines of both services (platform-contract.md#request-id).</summary>
    private sealed class CallersRequestId(IHttpContextAccessor caller) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (caller.HttpContext is { } http && RequestLineLogging.RequestId(http.Request) is { } id) request.Headers.Add(PlatformRequestIds.Header, id);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Whatever was no answer of search's own (its caller check's 401 and 403, a 404, a proxy's page) is this platform's
    /// fault, which the bank would otherwise take as its request refused and never send again.</summary>
    private sealed partial class SearchUnavailable(ILogger<SearchUnavailable> logger) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            if (exception is not (PlatformUnavailableException or PlatformRequestRejectedException)) return false;
            NoAnswer(logger, httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName, exception.Message);
            await ProblemResponses.Of(StatusCodes.Status503ServiceUnavailable, PlatformUnavailableException.Code, "The platform's search service did not answer.",
                "Send the same request again later; the request need not change.", new { problem = PlatformUnavailableException.Code }).ExecuteAsync(httpContext);
            return true;
        }

        // The message is the client's own, which holds no data.
        [LoggerMessage(Level = LogLevel.Warning, Message = "Platform {Operation}: search gave no answer of its own ({Reason})")]
        private static partial void NoAnswer(ILogger logger, string? operation, string reason);
    }
}
