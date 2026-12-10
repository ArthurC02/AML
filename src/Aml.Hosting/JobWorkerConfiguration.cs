using Aml.Infra.Jobs;
using Aml.Services;
using Aml.Services.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aml.Hosting;

public static class JobWorkerConfiguration
{
    /// <summary>The host registers its <see cref="BatchService"/> with the services for the job types it runs.</summary>
    public static void AddJobWorker(this IServiceCollection services, BatchOptions batchOptions)
    {
        services.AddSingleton<IJobStore, JobStore>();
        services.AddSingleton(batchOptions);
        // Long enough for running jobs to settle (JobWorker drains them); the host's default of 30 s is shorter than one job's deadline.
        services.Configure<HostOptions>(o => o.ShutdownTimeout = batchOptions.ShutdownTimeout);
        services.AddHostedService<JobWorker>();
    }
}
