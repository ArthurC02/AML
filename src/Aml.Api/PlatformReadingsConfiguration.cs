using Aml.Core.Pages;
using Aml.Core.Screening;
using Aml.Infra.Platform;
using Aml.Services;

namespace Aml.Api;

/// <summary>A Case's stage readings, the received pages and the grounding search's queries from the public-data platform
/// (platform-contract.md): Platform:Url, the platform's root, and Platform:TimeoutSeconds, one overall timeout for each call.</summary>
internal static partial class PlatformReadingsConfiguration
{
    /// <summary>Registers the platform's clients as the <see cref="INewsStageReadings"/>, the <see cref="IReceivedPages"/> and
    /// the <see cref="IWebSearch"/> when Platform:Url is set, and says whether it did. A URL that is not absolute http or https, or a timeout that cannot
    /// work, fails the start.</summary>
    public static bool AddPlatformReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var platform = configuration.GetSection("Platform");
        if (platform["Url"] is not { Length: > 0 } url) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Platform:Url must be an absolute http or https URL.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        if (!root.AbsolutePath.EndsWith('/')) root = new Uri(root.GetLeftPart(UriPartial.Path) + "/");
        // Batch:Timeout already bounds one analysis: the call takes no longer by default, and may be set shorter.
        var timeout = TimeSpan.FromSeconds(platform.GetValue<double?>("TimeoutSeconds") ?? batchOptions.Timeout.TotalSeconds);
        if (timeout <= TimeSpan.Zero || timeout > batchOptions.Timeout)
            throw new InvalidOperationException("Platform:TimeoutSeconds must be above zero and at most Batch:Timeout.");

        // The factory's own request log lines are left out: the client logs counts, status and time only.
        services.AddHttpClient(PlatformNewsStageReadings.HttpClientName, c =>
            {
                c.BaseAddress = root;
                c.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(PlatformNewsStageReadings.Handler)
            .RemoveAllLoggers();
        // Authentication of this host to the platform (one service identity over TLS) is decided with the infrastructure
        // code and added to this client then; none is sent today.
        services.AddSingleton<INewsStageReadings>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformNewsStageReadings>>();
            return new PlatformNewsStageReadings(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), (items, status, elapsed) => Called(logger, items, status, elapsed.TotalMilliseconds));
        });
        // The received pages: fetched, read and kept on the platform (a found page only until released); this host keeps no
        // page and runs no FETCH_PAGE job.
        // Each call is logged by its operation, status and time: never the URL or the page id.
        services.AddSingleton<IReceivedPages>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformDocuments>>();
            return new PlatformDocuments(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), (operation, status, elapsed) => DocumentCalled(logger, operation, status, elapsed.TotalMilliseconds));
        });
        // The grounding search's provider: the platform runs each query (searchWeb) with its own provider; this host composes
        // none. Each call is logged by its operation, status and time: never the query.
        services.AddSingleton<IWebSearch>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<PlatformWebSearch>>();
            return new PlatformWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(PlatformNewsStageReadings.HttpClientName), timeout,
                sp.GetRequiredService<TimeProvider>(), (status, elapsed) => DocumentCalled(logger, PlatformWebSearch.SearchWeb, status, elapsed.TotalMilliseconds));
        });
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform readText: {Items} items, status {Status}, {ElapsedMs:0} ms")]
    private static partial void Called(ILogger logger, int items, int? status, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform {Operation}: status {Status}, {ElapsedMs:0} ms")]
    private static partial void DocumentCalled(ILogger logger, string operation, int? status, double elapsedMs);
}
