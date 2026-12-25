using Aml.Infra.GoogleCloud;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Host;

/// <summary>The HTTP client of a service that answers by the platform contract: the bank host's of the platform, and the platform's
/// evidence-api's of its search. One identity (Platform:Audience) and one time limit (Platform:TimeoutSeconds) a process.</summary>
public static partial class PlatformClientConfiguration
{
    /// <param name="urlSetting">The setting under Platform: that holds the service's root.</param>
    public static IHttpClientBuilder AddPlatformClient(this IServiceCollection services, IConfiguration configuration, string name, string urlSetting)
    {
        var platform = configuration.GetSection("Platform");
        var root = Root(platform, urlSetting);
        // The factory's own request log lines are left out: a path can hold a page id.
        var client = services.AddHttpClient(name, c =>
            {
                c.BaseAddress = root;
                c.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(PlatformNewsStageReadings.Handler)
            .RemoveAllLoggers();
        if (Audience(platform, root, urlSetting) is { } audience) client.AddIdentity(configuration, audience);
        return client;
    }

    // Batch:Timeout already bounds one analysis: the call takes no longer by default, and may be set shorter.
    public static TimeSpan PlatformCallTimeout(this IConfiguration configuration, BatchOptions batchOptions)
    {
        var timeout = TimeSpan.FromSeconds(configuration.GetValue<double?>("Platform:TimeoutSeconds") ?? batchOptions.Timeout.TotalSeconds);
        if (timeout <= TimeSpan.Zero || timeout > batchOptions.Timeout)
            throw new InvalidOperationException("Platform:TimeoutSeconds must be above zero and at most Batch:Timeout.");
        return timeout;
    }

    private static Uri Root(IConfigurationSection platform, string urlSetting)
    {
        if (!Uri.TryCreate(platform[urlSetting], UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
            throw new InvalidOperationException($"Platform:{urlSetting} must be an absolute http or https URL.");
        // The operation's path is resolved under the root, so the root ends with '/'.
        return root.AbsolutePath.EndsWith('/') ? root : new Uri(root.GetLeftPart(UriPartial.Path) + "/");
    }

    // Null: the service checks no caller (one machine).
    private static string? Audience(IConfigurationSection platform, Uri root, string urlSetting)
    {
        if (platform["Audience"] is not { Length: > 0 } audience) return null;
        if (string.IsNullOrWhiteSpace(audience)) throw new InvalidOperationException("Platform:Audience is set but blank.");
        if (root.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"Platform:Audience needs an https Platform:{urlSetting}: the identity token would cross in the clear.");
        return audience;
    }

    private static void AddIdentity(this IHttpClientBuilder client, IConfiguration configuration, string audience)
    {
        client.Services.AddGoogleCloud(configuration);
        client.AddHttpMessageHandler(sp =>
        {
            var tokens = sp.GetRequiredService<IGoogleTokens>();
            var logger = sp.GetRequiredService<ILogger<PlatformIdentity>>();
            return new PlatformIdentity(ct => tokens.IdentityAsync(audience, ct), reason => NoIdentity(logger, reason));
        });
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform: no identity token could be obtained: {Reason}")]
    private static partial void NoIdentity(ILogger logger, string reason);
}
