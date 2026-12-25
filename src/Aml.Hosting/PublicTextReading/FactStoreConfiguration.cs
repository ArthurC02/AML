using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Aml.Hosting.PublicTextReading;

public static class FactStoreConfiguration
{
    public static void AddFactStore(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleCloud");
        services.AddSingleton(FactStoreSettings.Read(section["Project"], section["Dataset"], section["Location"]));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IFactStore, BigQueryFactStore>();
    }
}
