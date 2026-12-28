using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Platform.PublicTextReading;

namespace Aml.Platform.Roles;

internal static class AcquisitionRole
{
    public static void Compose(WebApplicationBuilder builder)
    {
        var batchOptions = builder.Configuration.ReadBatchOptions();
        builder.Services.AddCloudDocumentWork(builder.Services.AddCloudDocuments(builder.Configuration), batchOptions);
        PlatformRole.Require(builder.Configuration, "StageModels:LlmUrl");
        builder.Services.AddStageModels(builder.Configuration, batchOptions);
        builder.Configuration.RequireServedJudgmentVersion();
        builder.Services.AddNewsModel(builder.Configuration);
        builder.Services.AddPageFetching();
        builder.Services.AddPublicJudgments(builder.Configuration);
        builder.Services.AddFactStore(builder.Configuration);
    }

    public static void Map(WebApplication app) => app.MapDocumentTask();
}
