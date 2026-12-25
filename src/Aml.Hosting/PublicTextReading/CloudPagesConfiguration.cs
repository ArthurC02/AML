using Aml.Hosting.Host;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Judgments;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

/// <summary>The pages in Cloud Storage and their work by Cloud Tasks (cloud-platform.md#state), in place of the database's
/// <see cref="IPageStore"/> and its FETCH_PAGE jobs: the store and the sites' turns for every service, then the part each one does.</summary>
public static class CloudPagesConfiguration
{
    /// <summary>For an attempt to answer its own TIMEOUT before the queue calls it lost.</summary>
    private static readonly TimeSpan AnswerMargin = TimeSpan.FromSeconds(30);

    /// <summary>A bucket on a host that keeps its pages in its database would be taken for in use.</summary>
    public static void RequireNoCloudPages(this IConfiguration configuration)
    {
        if (!string.IsNullOrWhiteSpace(configuration["GoogleCloud:Bucket"])) throw new InvalidOperationException("GoogleCloud:Bucket is set but Platform:Role is not.");
    }

    public static CloudPageSettings AddCloudPages(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("GoogleCloud");
        var settings = CloudPageSettings.Read(key => section[key]) ?? throw new InvalidOperationException("Platform:Role is set but GoogleCloud:Bucket is not.");
        services.AddGoogleCloud(configuration);
        services.AddSingleton(settings);
        services.AddSingleton(sp => new CloudPageStore(sp.GetRequiredService<GoogleApi>(), settings, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IPageStore>(sp => sp.GetRequiredService<CloudPageStore>());
        services.AddSingleton<IPageTasks>(sp => sp.GetRequiredService<CloudPageStore>());
        services.AddSingleton<IJudgmentPages>(sp => sp.GetRequiredService<CloudPageStore>());
        services.AddSingleton<JudgmentProgressObject>();
        services.AddSingleton<IJudgmentProgress>(sp => sp.GetRequiredService<JudgmentProgressObject>());
        services.AddSingleton<IJudgmentCoverage>(sp => sp.GetRequiredService<JudgmentProgressObject>());
        // Taken up by the PoliteFetcher of a service that fetches (AddPageReading).
        services.AddSingleton<ISiteTurns>(sp => new BucketSiteTurns(sp.GetRequiredService<GoogleApi>(), settings, sp.GetRequiredService<TimeProvider>()));
        return settings;
    }

    /// <summary>The service that receives URLs and sweeps: it makes the tasks, so it must have the queue.</summary>
    public static void AddCloudPageSweep(this IServiceCollection services, CloudPageSettings settings)
    {
        if (settings.Queue is null) throw new InvalidOperationException("GoogleCloud:Tasks:Queue, Tasks:JudgmentQueue, Tasks:Url and Tasks:ServiceAccount are not set.");
        services.AddSingleton<PageSweeper>();
    }

    /// <summary>The service that does a task's work, its attempts the queue's. <see cref="PageFetcher"/> and what it reads with, and
    /// <see cref="IFactStore"/>, are the caller's to register.</summary>
    public static void AddCloudPageWork(this IServiceCollection services, CloudPageSettings settings, BatchOptions batchOptions)
    {
        if (settings.MaxAttempts is not { } attempts) throw new InvalidOperationException("GoogleCloud:Tasks:MaxAttempts is not set.");
        if (batchOptions.Timeout <= TimeSpan.Zero || batchOptions.Timeout + AnswerMargin > PageQueueSettings.DispatchDeadline)
            throw new InvalidOperationException("Batch:Timeout must be above zero and at most 9.5 minutes where page tasks are run.");
        services.AddSingleton(batchOptions with { MaxAttempts = attempts });
        services.AddSingleton<PageWork>();
    }
}
