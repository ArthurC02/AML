using Aml.Hosting.Host;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Judgments;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static class CloudDocumentsConfiguration
{
    private static readonly TimeSpan AnswerMargin = TimeSpan.FromSeconds(30);

    public static void RequireNoCloudDocuments(this IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(configuration["GoogleCloud:Bucket"])) throw new InvalidOperationException("GoogleCloud:Bucket is set but Platform:Role is not.");
    }

    public static CloudDocumentSettings AddCloudDocuments(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleCloud");
        var settings = CloudDocumentSettings.Read(key => section[key]) ?? throw new InvalidOperationException("Platform:Role is set but GoogleCloud:Bucket is not.");
        services.AddGoogleCloud(configuration);
        services.AddSingleton(settings);
        services.AddHttpContextAccessor();
        services.AddSingleton(sp => new CloudDocumentStore(sp.GetRequiredService<GoogleApi>(), settings, sp.GetRequiredService<TimeProvider>()) { AskedBy = AskedBy(sp.GetRequiredService<IHttpContextAccessor>()) });
        services.AddSingleton<IDocumentStore>(sp => sp.GetRequiredService<CloudDocumentStore>());
        services.AddSingleton<IDocumentTasks>(sp => sp.GetRequiredService<CloudDocumentStore>());
        services.AddSingleton<IJudgmentDocuments>(sp => sp.GetRequiredService<CloudDocumentStore>());
        services.AddSingleton<IJudgmentProgress, JudgmentProgressObject>();
        services.AddSingleton<ISiteTurns>(sp => new BucketSiteTurns(sp.GetRequiredService<GoogleApi>(), settings, sp.GetRequiredService<TimeProvider>()));
        return settings;
    }

    private static Func<DocumentAsker?> AskedBy(IHttpContextAccessor served) =>
        () => served.HttpContext is { } context ? new(RequestUse.Of(context).Caller, RequestLineLogging.RequestId(context.Request)) : null;

    public static void AddCloudDocumentSweep(this IServiceCollection services, CloudDocumentSettings settings)
    {
        if (settings.Queue is null) throw new InvalidOperationException("GoogleCloud:Tasks:Queue, Tasks:JudgmentQueue, Tasks:Url and Tasks:ServiceAccount are not set.");
        services.AddSingleton<DocumentSweeper>();
    }

    public static void AddCloudDocumentWork(this IServiceCollection services, CloudDocumentSettings settings, BatchOptions batchOptions)
    {
        if (settings.MaxAttempts is not { } attempts) throw new InvalidOperationException("GoogleCloud:Tasks:MaxAttempts is not set.");
        if (batchOptions.Timeout <= TimeSpan.Zero || batchOptions.Timeout + AnswerMargin > DocumentQueueSettings.DispatchDeadline)
            throw new InvalidOperationException("Batch:Timeout must be above zero and at most 9.5 minutes where document tasks are run.");
        services.AddSingleton(batchOptions with { MaxAttempts = attempts });
        services.AddSingleton(sp => RequestLineLogging.FetchLine(sp.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<DocumentWork>();
    }
}
