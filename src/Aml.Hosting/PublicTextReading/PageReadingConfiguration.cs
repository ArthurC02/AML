using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Jobs;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

public static class PageReadingConfiguration
{
    public static void AddPageReading(this IServiceCollection services)
    {
        services.AddPageJobOwner();
        services.AddSingleton<IPageStore>(sp => sp.GetRequiredService<PageStore>());
        services.AddSingleton(_ => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync));
        services.AddSingleton<Func<Uri, CancellationToken, Task<PageFetch>>>(sp =>
        {
            var fetcher = sp.GetRequiredService<PoliteFetcher>();
            return (url, ct) => WebPages.ReadAsync(fetcher, url, ct);
        });
        services.AddSingleton<PageReader>();
        services.AddSingleton<PageFetcher>();
        services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<PageFetcher>());
        services.AddSingleton<PageReceiver>();
        services.AddSingleton<IReceivedPages>(sp => sp.GetRequiredService<PageReceiver>());
    }

    /// <summary>The page store as the job store's owner alone: a host that keeps no page now may hold pages kept before, whose
    /// dead FETCH_PAGE jobs still fail them (pipeline-api-and-batch.md#sql-catalog).</summary>
    public static void AddPageJobOwner(this IServiceCollection services)
    {
        services.AddSingleton<PageStore>();
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<PageStore>());
    }
}
