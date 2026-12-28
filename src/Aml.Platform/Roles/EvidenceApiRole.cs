using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Platform.Roles;

internal static class EvidenceApiRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = builder.Configuration.ReadBatchOptions();
        builder.Services.AddCloudDocuments(builder.Configuration);
        builder.Services.AddSingleton<DocumentReceiver>();
        PlatformRole.Require(builder.Configuration, "StageModels:LlmUrl");
        builder.Services.AddReadings(builder.Configuration, batchOptions);
        builder.Services.AddPersonLookup(builder.Configuration);
        builder.Services.AddSearchClients(builder.Configuration, batchOptions);
        builder.Services.AddSingleton(Callers.Read(builder.Configuration));
    }

    public static void Map(WebApplication app)
    {
        app.UseCallerChecks();
        app.MapOpenApi();
        app.MapReadings();
        app.MapDocuments();
        app.MapLookups();
        app.MapSearches();
    }
}
