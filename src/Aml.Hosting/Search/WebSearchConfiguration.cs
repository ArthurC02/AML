using System.Net;
using Aml.Core.Search;
using Aml.Hosting.Host;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Search.Gemini;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Search;

/// <summary>The Grounding Search run in this process: the provider (external-sources.md#the-gemini-provider; none when Search:Provider
/// is unset, and then no search), the allowlist and the <see cref="PageReceiver"/> composed before it.</summary>
public static partial class WebSearchConfiguration
{
    public static void AddGroundingSearch(this IServiceCollection services, IConfiguration configuration)
    {
        var hosts = GroundingSearch.Hosts(configuration.GetSection("Search:AllowedHosts").Get<string[]>() ?? []);
        services.AddProvider(configuration);
        if (hosts.Count == 0 && configuration["Search:Provider"] is { Length: > 0 })
            throw new InvalidOperationException("Search:Provider is set and Search:AllowedHosts names no host: every search would be paid for and find nothing. Name the hosts whose pages a search keeps.");
        // Null without a provider: GetService then answers as for a service never added.
        services.AddSingleton<IGroundingSearch>(sp => sp.GetService<IWebSearch>() is { } provider ? Search(sp, provider, hosts) : null!);
    }

    private static GroundingSearch Search(IServiceProvider services, IWebSearch provider, IReadOnlyList<string> hosts)
    {
        var logger = services.GetRequiredService<ILogger<GroundingSearch>>();
        return new(provider, services.GetRequiredService<PageReceiver>(), hosts, services.GetRequiredService<TimeProvider>(), e => SubmitFailed(logger, e.GetType().Name));
    }

    // The type alone: a store's message may hold a URL.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Grounding Search: the pages kept were not submitted ({Reason})")]
    private static partial void SubmitFailed(ILogger logger, string reason);

    private static void AddProvider(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Search");
        var timeout = section.GetValue<double?>("TimeoutSeconds") is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        var settings = GeminiSettings.NamesVertex(section["Provider"])
            ? GeminiSettings.ReadVertex(configuration["GoogleCloud:Project"], section["Vertex:Location"], section["Vertex:Model"], timeout)
            : GeminiSettings.Read(section["Provider"], section["Gemini:ApiKey"], section["Gemini:Model"], section["Gemini:BaseUrl"], timeout);
        if (settings is not { } gemini) return;
        if (gemini.OnVertex) services.AddGoogleCloud(configuration);
        // The factory's own request log lines are left out (they would name each redirect link); nothing of a call is logged.
        services.AddHttpClient(GeminiWebSearch.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => GeminiWebSearch.Handler(Dns.GetHostAddressesAsync))
            .RemoveAllLoggers();
        services.AddSingleton<IWebSearch>(sp => new GeminiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(GeminiWebSearch.HttpClientName),
            gemini, Dns.GetHostAddressesAsync, sp.GetRequiredService<TimeProvider>(), gemini.OnVertex ? sp.GetRequiredService<IGoogleTokens>() : null));
    }
}
