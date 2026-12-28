using Aml.Infra.Jobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aml.Hosting.Host;

public static class JobWorkerConfiguration
{
    public static BatchOptions ReadBatchOptions(this IConfiguration configuration)
    {
        var options = configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
        options.Validate();
        return options;
    }

    public static void AddJobWorker(this IServiceCollection services, BatchOptions batchOptions)
    {
        services.AddSingleton<IJobStore, JobStore>();
        services.AddSingleton(batchOptions);
        services.AddSingleton<JobDispatcher>();
        services.Configure<HostOptions>(o => o.ShutdownTimeout = batchOptions.ShutdownTimeout);
        services.AddHostedService<JobWorker>();
    }
}
