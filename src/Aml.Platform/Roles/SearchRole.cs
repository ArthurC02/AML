using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Platform.Roles;

internal static class SearchRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        builder.Services.AddCloudDocumentSweep(builder.Services.AddCloudDocuments(builder.Configuration));
        builder.Services.AddSingleton<DocumentReceiver>();
        builder.Services.AddJudgmentCollection(builder.Configuration);
        PlatformRole.Require(builder.Configuration, "Search:Provider");
        builder.Services.AddGroundingSearch(builder.Configuration);
    }

    public static void Map(WebApplication app)
    {
        app.Use((context, next) =>
        {
            RequestUse.Of(context).Caller = Callers.NamedIn(context.Request);
            return next(context);
        });
        app.MapSubmission();
        app.MapInternalSearch();
        app.MapDocumentSweep();
        app.MapCollection();
    }
}
