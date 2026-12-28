using Aml.Infra.GoogleCloud;
using Aml.Infra.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.Host;

public static class GoogleCloudConfiguration
{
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

    public static string? Caller(this HttpRequest request)
    {
        var token = request.Headers.TryGetValue(CloudRunCaller.CheckedFirst, out var first) ? first : request.Headers.Authorization;
        return token is [{ } only] ? CloudRunCaller.Of(only) : null;
    }

    public static bool IsCaller(this string account) => CloudRunCaller.IsServiceAccount(account);

    private static void AddClient(this IServiceCollection services, string name, bool useProxy) =>
        services.AddHttpClient(name, c => c.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => ServiceHandler.Create(useProxy))
            .RemoveAllLoggers();

    private static HttpClient Client(IServiceProvider sp, string name) => sp.GetRequiredService<IHttpClientFactory>().CreateClient(name);
}
