using System.Net;
using Aml.Core.Pages;
using Aml.Infra.Search;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting;

/// <summary>The grounding search's provider (external-sources.md#the-gemini-provider), composed alike by the host that searches:
/// the platform's (searchWeb), or the bank host's without Platform:Url.</summary>
public static class WebSearchConfiguration
{
    /// <summary>Registers the provider Search:Provider names as the <see cref="IWebSearch"/>, with Search:Gemini:ApiKey,
    /// Search:Gemini:Model, Search:Gemini:BaseUrl and its one call's time limit, Search:TimeoutSeconds (read here only); none
    /// when Search:Provider is unset. A setting that cannot work stops the start (<see cref="GeminiWebSearch.Settings"/>, its
    /// message never holding the key).</summary>
    public static void AddWebSearchProvider(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Search");
        var timeout = section.GetValue<double?>("TimeoutSeconds") is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        if (GeminiWebSearch.Settings(section["Provider"], section["Gemini:ApiKey"], section["Gemini:Model"], section["Gemini:BaseUrl"], timeout) is not { } gemini) return;
        // The factory's own request log lines are left out (they would name each redirect link); nothing of a call is logged.
        services.AddHttpClient(GeminiWebSearch.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => GeminiWebSearch.Handler(Dns.GetHostAddressesAsync))
            .RemoveAllLoggers();
        services.AddSingleton<IWebSearch>(sp => new GeminiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(GeminiWebSearch.HttpClientName),
            gemini, Dns.GetHostAddressesAsync, sp.GetRequiredService<TimeProvider>()));
    }
}
