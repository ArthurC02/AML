using System.Net;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Core.PublicText;
using Aml.Infra.Jobs;
using Aml.Infra.Models;
using Aml.Infra.Persistence;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Web;
using Aml.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Aml.Hosting;

/// <summary>What both hosts compose alike to keep a job table and to fetch and read received pages
/// (external-sources.md#received-url-source-2): the bank host in the one-application mode, the platform always.</summary>
public static class PageReadingConfiguration
{
    /// <summary>The host's own SQLite file (Database:ConnectionString), created or upgraded at the start, and the health check
    /// <c>/health</c> answers by (one query on it). Both hosts use the one schema; on the platform only the page and job tables
    /// ever get a row (pipeline-api-and-batch.md#persistence).</summary>
    public static SqliteDatabase AddDatabase(this IServiceCollection services, IConfiguration configuration, string defaultFile)
    {
        var db = new SqliteDatabase(configuration["Database:ConnectionString"] ?? $"Data Source={defaultFile}");
        db.Upgrade();
        services.AddSingleton(db);
        services.AddHealthChecks().AddAsyncCheck("database", async ct =>
        {
            await using var c = await db.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = db.Sql["System.Ping"];
            await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        });
        return db;
    }

    /// <summary>The news models are optional: without NewsModels:Directory a text is read by rules alone (docs/decisions.md#licences).</summary>
    public static void AddNewsModel(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration["NewsModels:Directory"] is { Length: > 0 } modelDirectory)
            services.AddSingleton<INewsModel>(new OnnxNewsModel(modelDirectory));
    }

    /// <summary>The job table and the worker that runs it. The host registers its <see cref="BatchService"/> with the services
    /// for the job types it runs.</summary>
    public static void AddJobWorker(this IServiceCollection services, BatchOptions batchOptions)
    {
        services.AddSingleton<IJobStore, JobStore>();
        services.AddSingleton(batchOptions);
        // Long enough for running jobs to settle (JobWorker drains them); the host's default of 30 s is shorter than one job's deadline.
        services.Configure<HostOptions>(o => o.ShutdownTimeout = batchOptions.ShutdownTimeout);
        services.AddHostedService<JobWorker>();
    }

    /// <summary>Pages received by URL, kept in this host's page table and fetched politely through the URL guard, which resolves
    /// every host with the system DNS; read with the news model and stage models registered.</summary>
    public static void AddPageReading(this IServiceCollection services)
    {
        services.AddSingleton<IPageStore, PageStore>();
        services.AddSingleton(_ => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync));
        services.AddSingleton<Func<Uri, CancellationToken, Task<PageFetch>>>(sp =>
        {
            var fetcher = sp.GetRequiredService<PoliteFetcher>();
            return (url, ct) => WebPages.ReadAsync(fetcher, url, ct);
        });
        services.AddSingleton<PageService>();
        services.AddSingleton<IReceivedPages>(sp => sp.GetRequiredService<PageService>());
    }
}
