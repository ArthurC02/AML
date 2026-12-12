using System.Net;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.Search;

/// <summary>The grounding search's provider (external-sources.md#the-gemini-provider); none when Search:Provider is unset.</summary>
public static class WebSearchConfiguration
{
    public static void AddWebSearchProvider(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Search");
        var timeout = section.GetValue<double?>("TimeoutSeconds") is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        if (GeminiSettings.Read(section["Provider"], section["Gemini:ApiKey"], section["Gemini:Model"], section["Gemini:BaseUrl"], timeout) is not { } gemini) return;
        // The factory's own request log lines are left out (they would name each redirect link); nothing of a call is logged.
        services.AddHttpClient(GeminiWebSearch.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => GeminiWebSearch.Handler(Dns.GetHostAddressesAsync))
            .RemoveAllLoggers();
        services.AddSingleton<IWebSearch>(sp => new GeminiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(GeminiWebSearch.HttpClientName),
            gemini, Dns.GetHostAddressesAsync, sp.GetRequiredService<TimeProvider>()));
    }
}
