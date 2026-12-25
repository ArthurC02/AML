using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Platform.Roles;

internal static class SearchRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        builder.Services.AddCloudPageSweep(builder.Services.AddCloudPages(builder.Configuration));
        builder.Services.AddSingleton<PageReceiver>();
        builder.Services.AddJudgmentCollection(builder.Configuration);
        PlatformRole.Require(builder.Configuration, "Search:Provider");
        builder.Services.AddGroundingSearch(builder.Configuration);
    }

    public static void Map(WebApplication app)
    {
        app.MapSubmission();
        app.MapInternalSearch();
        app.MapPageSweep();
        app.MapCollection();
    }
}
