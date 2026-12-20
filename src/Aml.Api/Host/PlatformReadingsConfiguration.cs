using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.Search.Platform;
using Aml.Services.Jobs;

namespace Aml.Api.Host;

/// <summary>Platform:Url and Platform:TimeoutSeconds (platform-contract.md).</summary>
internal static partial class PlatformReadingsConfiguration
{
    /// <summary>False when Platform:Url is unset.</summary>
    public static bool AddPlatformReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var platform = configuration.GetSection("Platform");
        if (platform["Url"] is not { Length: > 0 } url) return false;
        var root = PlatformRoot(url);
        var timeout = CallTimeout(platform, batchOptions);

        // The factory's own request log lines are left out: the client logs counts, status and time only.
        services.AddHttpClient(PlatformNewsStageReadings.HttpClientName, c =>
            {
                c.BaseAddress = root;
                c.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(PlatformNewsStageReadings.Handler)
            .AddHttpMessageHandler(sp =>
            {
                var logger = sp.GetRequiredService<ILogger<PlatformRequestIds>>();
                return new PlatformRequestIds((operation, id) => Sending(logger, operation, id));
            })
            .RemoveAllLoggers();
        // The client sends no credentials (docs/plan/architecture-review.md#identity-and-authorization).
        services.AddSingleton<INewsStageReadings>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformNewsStageReadings>>();
            return new PlatformNewsStageReadings(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), KnownCode, (items, status, elapsed) => Called(logger, items, status, elapsed.TotalMilliseconds));
        });
        // Never the URL or the page id is logged.
        services.AddSingleton<IReceivedPages>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformDocuments>>();
            return new PlatformDocuments(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), KnownCode, (operation, status, elapsed) => DocumentCalled(logger, operation, status, elapsed.TotalMilliseconds));
        });
        // Never the query is logged.
        services.AddSingleton<IWebSearch>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformWebSearch>>();
            return new PlatformWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), (status, elapsed) => DocumentCalled(logger, PlatformWebSearch.SearchWeb, status, elapsed.TotalMilliseconds));
        });
        return true;
    }

    private static Uri PlatformRoot(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Platform:Url must be an absolute http or https URL.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        return root.AbsolutePath.EndsWith('/') ? root : new Uri(root.GetLeftPart(UriPartial.Path) + "/");
    }

    // Batch:Timeout already bounds one analysis: the call takes no longer by default, and may be set shorter.
    private static TimeSpan CallTimeout(IConfigurationSection platform, BatchOptions batchOptions)
    {
        var timeout = TimeSpan.FromSeconds(platform.GetValue<double?>("TimeoutSeconds") ?? batchOptions.Timeout.TotalSeconds);
        if (timeout <= TimeSpan.Zero || timeout > batchOptions.Timeout)
            throw new InvalidOperationException("Platform:TimeoutSeconds must be above zero and at most Batch:Timeout.");
        return timeout;
    }

    // The bank's code catalog, given to the readers' answer checks: the clients name no catalog of the Case's.
    private static bool KnownCode(string code, string kind) => CodeCatalog.All.ContainsKey((kind, code));

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform readText: {Items} items, status {Status}, {ElapsedMs:0} ms")]
    private static partial void Called(ILogger logger, int items, int? status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: sending request {RequestId}")]
    private static partial void Sending(ILogger logger, string operation, string requestId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: status {Status}, {ElapsedMs:0} ms")]
    private static partial void DocumentCalled(ILogger logger, string operation, int? status, double elapsedMs);
}
