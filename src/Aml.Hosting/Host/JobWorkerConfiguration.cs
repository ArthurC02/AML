using Aml.Infra.Jobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aml.Hosting.Host;

public static class JobWorkerConfiguration
{
    public static BatchOptions ReadBatchOptions(this IConfiguration configuration) => configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();

    /// <summary>The dispatcher runs the job types whose <see cref="IJobHandler"/> the host registers; another known type is
    /// JOB_NOT_ON_THIS_HOST.</summary>
    public static void AddJobWorker(this IServiceCollection services, BatchOptions batchOptions)
    {
        services.AddSingleton<IJobStore, JobStore>();
        services.AddSingleton(batchOptions);
        services.AddSingleton<JobDispatcher>();
        // Long enough for running jobs to settle (JobWorker drains them); the host's default of 30 s is shorter than one job's deadline.
        services.Configure<HostOptions>(o => o.ShutdownTimeout = batchOptions.ShutdownTimeout);
        services.AddHostedService<JobWorker>();
    }
}
