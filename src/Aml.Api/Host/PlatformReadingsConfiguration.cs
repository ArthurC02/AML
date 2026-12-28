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
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Api.Host;

internal static partial class PlatformReadingsConfiguration
{
    public static bool AddPlatformReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        if (configuration["Platform:Url"] is not { Length: > 0 }) return false;
        if (configuration.GetSection("Search:AllowedHosts").GetChildren().Any())
            throw new InvalidOperationException("Search:AllowedHosts is the platform's setting where Platform:Url is set, and this host's own would be ignored: set it on the platform and remove it here.");
        services.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ToPlatform(configuration, "Url").AddHttpMessageHandler(RequestIds);
        var timeout = configuration.PlatformCallTimeout(batchOptions);
        services.AddSingleton(sp => new PlatformCall(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<INewsStageReadings>(sp => new KeptReadings(StageReadings(sp), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IPublicDocuments>(Documents);
        services.AddSingleton<IGroundingSearch>(sp => new PlatformSearch(Call(sp), PlatformSearch.Contract, Observed(Logger<PlatformSearch>(sp), PlatformSearch.SearchWeb)));
        services.AddSingleton<IJudgmentLookup>(sp => new PlatformJudgmentLookup(Call(sp), Observed(Logger<PlatformJudgmentLookup>(sp), PlatformJudgmentLookup.LookupPersons)));
        return true;
    }

    private static PlatformRequestIds RequestIds(IServiceProvider services)
    {
        var logger = Logger<PlatformRequestIds>(services);
        return new((operation, id) => Sending(logger, operation, id));
    }

    private static PlatformNewsStageReadings StageReadings(IServiceProvider services)
    {
        var logger = Logger<PlatformNewsStageReadings>(services);
        return new(Call(services), KnownCode, (items, status, elapsed) =>
        {
            Called(logger, items, status, elapsed.TotalMilliseconds);
            WarnIfRefused(logger, status);
        });
    }

    private static PlatformDocuments Documents(IServiceProvider services)
    {
        var logger = Logger<PlatformDocuments>(services);
        return new(Call(services), KnownCode, (operation, status, elapsed) => Observed(logger, operation)(status, elapsed));
    }

    private static PlatformCall Call(IServiceProvider services) => services.GetRequiredService<PlatformCall>();

    private static ILogger<T> Logger<T>(IServiceProvider services) => services.GetRequiredService<ILogger<T>>();

    private static Action<int?, TimeSpan> Observed(ILogger logger, string operation) => (status, elapsed) =>
    {
        DocumentCalled(logger, operation, status, elapsed.TotalMilliseconds);
        WarnIfRefused(logger, status);
    };

    private static void WarnIfRefused(ILogger logger, int? status)
    {
        if (status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden) IdentityRefused(logger, status.Value);
    }

    private static bool KnownCode(string code, string kind) => CodeCatalog.Table.All.ContainsKey((kind, code));

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform readText: {Items} items, status {Status}, {ElapsedMs:0} ms")]
    private static partial void Called(ILogger logger, int items, int? status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform: it refused this host's identity with {Status}; check Platform:Audience and this host's right to invoke it")]
    private static partial void IdentityRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: sending request {RequestId}")]
    private static partial void Sending(ILogger logger, string operation, string requestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: status {Status}, {ElapsedMs:0} ms")]
    private static partial void DocumentCalled(ILogger logger, string operation, int? status, double elapsedMs);
}
