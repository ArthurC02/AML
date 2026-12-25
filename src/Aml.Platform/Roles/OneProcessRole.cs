using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;

namespace Aml.Platform.Roles;

internal static class OneProcessRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = builder.Configuration.ReadBatchOptions();
        batchOptions.Validate();
        builder.Services.AddReadings(builder.Configuration, batchOptions);
        builder.Services.AddDatabase(builder.Configuration, "aml-platform.db");
        builder.Services.AddDocumentReading();
        builder.Services.AddGroundingSearch(builder.Configuration);
        builder.Services.AddJobWorker(batchOptions);
    }

    public static void Map(WebApplication app)
    {
        app.MapOpenApi();
        app.MapReadings();
        app.MapDocuments();
        app.MapSearches();
    }
}
