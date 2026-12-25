using Aml.Infra.GoogleCloud;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.Host;

/// <summary>This process's Google identity (cloud-platform.md#settings): GoogleCloud:Federation:* on the bank's cluster, else the
/// metadata server's.</summary>
public static class GoogleCloudConfiguration
{
    /// <summary>Asked by each part that calls Google; composed once.</summary>
    public static void AddGoogleCloud(this IServiceCollection services, IConfiguration configuration)
    {
        if (services.Any(s => s.ServiceType == typeof(IGoogleTokens))) return;
        var section = configuration.GetSection("GoogleCloud:Federation");
        var federation = FederationSettings.Read(section["Audience"], section["TokenFile"], section["ServiceAccount"]);
        services.AddClient(GoogleApi.HttpClientName, useProxy: true);
        services.AddClient(MetadataTokens.HttpClientName, useProxy: false);
        services.AddSingleton<IGoogleTokens>(sp => federation is null
            ? new MetadataTokens(Client(sp, MetadataTokens.HttpClientName), sp.GetRequiredService<TimeProvider>())
            : new FederationTokens(Client(sp, GoogleApi.HttpClientName), sp.GetRequiredService<TimeProvider>(), federation));
        services.AddSingleton(sp => new GoogleApi(Client(sp, GoogleApi.HttpClientName), sp.GetRequiredService<IGoogleTokens>(), sp.GetRequiredService<TimeProvider>()));
    }

    // The factory's own request log lines are left out: a URL can name an audience, an object or a page.
    private static void AddClient(this IServiceCollection services, string name, bool useProxy) =>
        services.AddHttpClient(name, c => c.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => GoogleApi.Handler(useProxy))
            .RemoveAllLoggers();

    private static HttpClient Client(IServiceProvider sp, string name) => sp.GetRequiredService<IHttpClientFactory>().CreateClient(name);
}
