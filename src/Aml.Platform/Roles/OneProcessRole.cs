using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;

namespace Aml.Platform.Roles;

/// <summary>Platform:Role unset: every operation, the pages and their fetch jobs in the process's own database.</summary>
internal static class OneProcessRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = PlatformRole.Batch(builder.Configuration);
        batchOptions.Validate();
        builder.Services.AddReadings(builder.Configuration, batchOptions);
        // The bank's schema, but only the page and job tables are ever written: no Case, list or customer reaches it.
        builder.Services.AddDatabase(builder.Configuration, "aml-platform.db");
        builder.Services.AddPageReading();
        builder.Services.AddGroundingSearch(builder.Configuration);
        // FETCH_PAGE's handler alone (AddPageReading): the other job types are dead-lettered JOB_NOT_ON_THIS_HOST, an unknown type INVALID_PAYLOAD.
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
