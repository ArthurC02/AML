using Aml.Hosting.PublicTextReading;
using Aml.Services.Jobs;

namespace Aml.Platform.Roles;

/// <summary>What one process of the platform is (cloud-platform.md#services), chosen once, at the start: the services it composes and
/// the operations it maps. An operation it does not map is 404.</summary>
public sealed record PlatformRole(Action<WebApplicationBuilder> Compose, Action<WebApplication> Map)
{
    /// <summary>Cloud Run kills a stopping instance after 10 s: what is left is for the telemetry's last export.</summary>
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(8);

    /// <summary>A role that is unknown, or lacks a setting it needs, stops the start.</summary>
    public static PlatformRole Of(IConfiguration configuration) => configuration["Platform:Role"] switch
    {
        null or "" => OneProcess(configuration),
        "evidence-api" => Service(EvidenceApiRole.Compose, EvidenceApiRole.Map),
        "search" => Service(SearchRole.Compose, SearchRole.Map),
        "acquisition" => Service(AcquisitionRole.Compose, AcquisitionRole.Map),
        _ => throw new InvalidOperationException("Platform:Role must be evidence-api, search or acquisition, or unset."),
    };

    /// <summary>For a setting the one process may leave out, and a role is of no use without.</summary>
    internal static void Require(IConfiguration configuration, string setting)
    {
        if (string.IsNullOrWhiteSpace(configuration[setting])) throw new InvalidOperationException($"{setting} is not set.");
    }

    internal static BatchOptions Batch(IConfiguration configuration) => configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();

    private static PlatformRole OneProcess(IConfiguration configuration)
    {
        configuration.RequireNoCloudPages();
        return new(OneProcessRole.Compose, OneProcessRole.Map);
    }

    private static PlatformRole Service(Action<WebApplicationBuilder> compose, Action<WebApplication> map) =>
        new(builder => compose(StoppingInTime(builder)), map);

    private static WebApplicationBuilder StoppingInTime(WebApplicationBuilder builder)
    {
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = StopTime);
        return builder;
    }
}
