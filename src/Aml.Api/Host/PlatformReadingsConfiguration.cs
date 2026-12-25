using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Hosting.Host;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Api.Host;

/// <summary>Platform:Url, Platform:Audience and Platform:TimeoutSeconds (platform-contract.md).</summary>
internal static partial class PlatformReadingsConfiguration
{
    /// <summary>False when Platform:Url is unset.</summary>
    public static bool AddPlatformReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        if (configuration["Platform:Url"] is not { Length: > 0 }) return false;
        if (configuration.GetSection("Search:AllowedHosts").GetChildren().Any())
            throw new InvalidOperationException("Search:AllowedHosts is the platform's setting where Platform:Url is set, and this host's own would be ignored: set it on the platform and remove it here.");
        var client = services.AddPlatformClient(configuration, PlatformNewsStageReadings.HttpClientName, "Url");
        var timeout = configuration.PlatformCallTimeout(batchOptions);
        // Inside the identity's handler, so no request is logged as sent that found no token.
        client.AddHttpMessageHandler(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformRequestIds>>();
            return new PlatformRequestIds((operation, id) => Sending(logger, operation, id));
        });
        services.AddSingleton<INewsStageReadings>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformNewsStageReadings>>();
            return new PlatformNewsStageReadings(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), KnownCode, (items, status, elapsed) =>
                {
                    Called(logger, items, status, elapsed.TotalMilliseconds);
                    WarnIfRefused(logger, status);
                });
        });
        // Never the URL or the page id is logged.
        services.AddSingleton<IReceivedPages>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformDocuments>>();
            return new PlatformDocuments(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), KnownCode, (operation, status, elapsed) => Observed(logger, operation, status, elapsed));
        });
        // Never the query is logged.
        services.AddSingleton<IGroundingSearch>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformSearch>>();
            return new PlatformSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), PlatformSearch.Contract, timeout,
                sp.GetRequiredService<TimeProvider>(), (status, elapsed) => Observed(logger, PlatformSearch.SearchWeb, status, elapsed));
        });
        // Never a name form or the birth year is logged.
        services.AddSingleton<IJudgmentLookup>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformJudgmentLookup>>();
            return new PlatformJudgmentLookup(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), (status, elapsed) => Observed(logger, PlatformJudgmentLookup.LookupPersons, status, elapsed));
        });
        return true;
    }

    private static void Observed(ILogger logger, string operation, int? status, TimeSpan elapsed)
    {
        DocumentCalled(logger, operation, status, elapsed.TotalMilliseconds);
        WarnIfRefused(logger, status);
    }

    // The call counts as the platform unavailable: said here, or it would read as an outage.
    private static void WarnIfRefused(ILogger logger, int? status)
    {
        if (status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden) IdentityRefused(logger, status.Value);
    }

    // The bank's code catalog, given to the readers' answer checks: the clients name no catalog of the Case's.
    private static bool KnownCode(string code, string kind) => CodeCatalog.All.ContainsKey((kind, code));

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform readText: {Items} items, status {Status}, {ElapsedMs:0} ms")]
    private static partial void Called(ILogger logger, int items, int? status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform: it refused this host's identity with {Status}; check Platform:Audience and this host's right to invoke it")]
    private static partial void IdentityRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: sending request {RequestId}")]
    private static partial void Sending(ILogger logger, string operation, string requestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: status {Status}, {ElapsedMs:0} ms")]
    private static partial void DocumentCalled(ILogger logger, string operation, int? status, double elapsedMs);
}
