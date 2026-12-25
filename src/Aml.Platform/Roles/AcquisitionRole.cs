using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Platform.PublicTextReading;

namespace Aml.Platform.Roles;

/// <summary>Data acquisition: one page task a request, from its fetch to its facts.</summary>
internal static class AcquisitionRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = builder.Configuration.ReadBatchOptions();
        builder.Services.AddCloudPageWork(builder.Services.AddCloudPages(builder.Configuration), batchOptions);
        // Without the model a page would be kept READ with no judgment, and nothing reads it again.
        PlatformRole.Require(builder.Configuration, "StageModels:LlmUrl");
        builder.Services.AddStageModels(builder.Configuration, batchOptions, servesJudgments: true);
        builder.Services.AddNewsModel(builder.Configuration);
        builder.Services.AddPageFetching();
        builder.Services.AddPublicJudgments(builder.Configuration);
        builder.Services.AddFactStore(builder.Configuration);
    }

    public static void Map(WebApplication app) => app.MapPageTask();
}
