using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;
using Aml.Platform.Host;
using Aml.Services.Jobs;
using Microsoft.AspNetCore.Diagnostics;

namespace Aml.Platform.Roles;

public static partial class SearchClients
{
    public const string HttpClientName = "aml-search";

    public static void AddSearchClients(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        PlatformRole.Require(configuration, "Platform:SearchUrl");
        PlatformRole.Require(configuration, "Platform:Audience");
        PlatformRole.Require(configuration, "Platform:TimeoutSeconds");
        var timeout = configuration.PlatformCallTimeout(batchOptions);
        services.AddHttpContextAccessor();
        services.AddHttpClient(HttpClientName).ToPlatform(configuration, "SearchUrl").AddHttpMessageHandler(sp => new CallerHeaders(sp.GetRequiredService<IHttpContextAccessor>()));
        services.AddSingleton<IDocumentSubmission>(sp => new PlatformSubmission(Call(sp, timeout), PlatformSubmission.Internal));
        services.AddSingleton<IGroundingSearch>(sp => new PlatformSearch(Call(sp, timeout), PlatformSearch.Internal));
        services.AddExceptionHandler<SearchUnavailable>();
    }

    private static PlatformCall Call(IServiceProvider services, TimeSpan timeout) =>
        new(services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName), timeout, services.GetRequiredService<TimeProvider>());

    private sealed class CallerHeaders(IHttpContextAccessor served) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (served.HttpContext is { } http && RequestLineLogging.RequestId(http.Request) is { } id) request.Headers.Add(PlatformRequestIds.Header, id);
            if (served.HttpContext?.Features.Get<Caller>() is { } caller) request.Headers.Add(Callers.Header, caller.Name);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed partial class SearchUnavailable(ILogger<SearchUnavailable> logger) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            if (exception is not (PlatformUnavailableException or PlatformRequestRejectedException)) return false;
            NoAnswer(logger, httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName, exception.Message);
            await new CodedProblem(StatusCodes.Status503ServiceUnavailable, PlatformUnavailableException.Code, "The platform's search service did not answer.",
                "Send the same request again later; the request need not change.").With(new { problem = PlatformUnavailableException.Code }).ExecuteAsync(httpContext);
            return true;
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "Platform {Operation}: search gave no answer of its own ({Reason})")]
        private static partial void NoAnswer(ILogger logger, string? operation, string reason);
    }
}
