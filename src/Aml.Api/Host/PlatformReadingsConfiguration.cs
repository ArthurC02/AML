using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Hosting.Host;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Api.Host;

internal static partial class PlatformReadingsConfiguration
{
    public static bool AddPlatformReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        if (configuration["Platform:Url"] is not { Length: > 0 }) return false;
        if (configuration.GetSection("Search:AllowedHosts").GetChildren().Any())
            throw new InvalidOperationException("Search:AllowedHosts is the platform's setting where Platform:Url is set, and this host's own would be ignored: set it on the platform and remove it here.");
        var client = services.AddPlatformClient(configuration, PlatformNewsStageReadings.HttpClientName, "Url");
        var timeout = configuration.PlatformCallTimeout(batchOptions);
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
        services.AddSingleton<IPublicDocuments>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformDocuments>>();
            return new PlatformDocuments(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), KnownCode, (operation, status, elapsed) => Observed(logger, operation, status, elapsed));
        });
        services.AddSingleton<IGroundingSearch>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformSearch>>();
            return new PlatformSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), PlatformSearch.Contract, timeout,
                sp.GetRequiredService<TimeProvider>(), (status, elapsed) => Observed(logger, PlatformSearch.SearchWeb, status, elapsed));
        });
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

    private static void WarnIfRefused(ILogger logger, int? status)
    {
        if (status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden) IdentityRefused(logger, status.Value);
    }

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
