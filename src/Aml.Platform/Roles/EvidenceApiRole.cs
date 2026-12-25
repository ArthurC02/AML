using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Platform.Roles;

/// <summary>The whole contract, to the bank: pages and texts are read here, what submits or searches is asked of search.</summary>
internal static class EvidenceApiRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = builder.Configuration.ReadBatchOptions();
        builder.Services.AddCloudPages(builder.Configuration);
        builder.Services.AddSingleton<PageReceiver>();
        PlatformRole.Require(builder.Configuration, "StageModels:LlmUrl");
        builder.Services.AddReadings(builder.Configuration, batchOptions);
        builder.Services.AddPersonLookup(builder.Configuration);
        builder.Services.AddSearchClients(builder.Configuration, batchOptions);
    }

    public static void Map(WebApplication app)
    {
        app.MapOpenApi();
        app.MapReadings();
        app.MapDocuments();
        app.MapLookups();
        app.MapSearches();
    }
}
