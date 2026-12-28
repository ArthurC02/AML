using Aml.Hosting.PublicTextReading;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;

namespace Aml.Platform.Roles;

public sealed record PlatformRole(Action<WebApplicationBuilder> Compose, Action<WebApplication> Map)
{
    private static readonly TimeSpan StopTime = TimeSpan.FromSeconds(8);

    public static PlatformRole Of(IConfiguration configuration) => configuration["Platform:Role"] switch
    {
        null or "" => OneProcess(configuration),
        "evidence-api" => Service(EvidenceApiRole.Compose, EvidenceApiRole.Map),
        "search" => Service(SearchRole.Compose, SearchRole.Map),
        "acquisition" => Service(AcquisitionRole.Compose, app => app.MapDocumentTask()),
        _ => throw new InvalidOperationException("Platform:Role must be evidence-api, search or acquisition, or unset."),
    };

    internal static void Require(IConfiguration configuration, string setting)
    {
        if (string.IsNullOrWhiteSpace(configuration[setting])) throw new InvalidOperationException($"{setting} is not set.");
    }

    private static PlatformRole OneProcess(IConfiguration configuration)
    {
        configuration.RequireNoCloudDocuments();
        if (configuration.GetSection(Callers.Section).Exists())
            throw new InvalidOperationException("Callers is set but Platform:Role is not: nothing in front of the one process proves who calls.");
        return new(OneProcessRole.Compose, OneProcessRole.Map);
    }

    private static PlatformRole Service(Action<WebApplicationBuilder> compose, Action<WebApplication> map) => new(builder =>
    {
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = StopTime);
        compose(builder);
    }, map);
}
