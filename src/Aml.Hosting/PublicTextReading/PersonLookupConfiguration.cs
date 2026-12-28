using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Lookups;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static partial class PersonLookupConfiguration
{
    public static void AddPersonLookup(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleCloud");
        services.AddSingleton(FactStoreSettings.Read(section["Project"], section["Dataset"], section["Location"]));
        services.AddSingleton<PersonIndex>();
        services.AddSingleton<IPersonIndex>(sp =>
            ActivatorUtilities.CreateInstance<FreshPersonIndex>(sp, ObserveReads(sp.GetRequiredService<ILogger<FreshPersonIndex>>())));
        services.AddSingleton<PersonLookup>();
    }

    public static Action<KeyedDocuments?, Exception?> ObserveReads(ILogger logger) => (read, failure) =>
    {
        if (read is null) NotRead(logger, failure);
        else WasRead(logger, read.Skipped == 0 ? LogLevel.Information : LogLevel.Warning, read.Rows, read.Skipped);
    };

    [LoggerMessage(Message = "Person index read: {Rows} rows, {Skipped} skipped that could not be read")]
    private static partial void WasRead(ILogger logger, LogLevel level, int rows, int skipped);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Person index not read")]
    private static partial void NotRead(ILogger logger, Exception? failure);
}
