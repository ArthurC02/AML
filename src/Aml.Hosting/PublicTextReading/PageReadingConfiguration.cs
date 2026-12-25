using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Jobs;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

public static class PageReadingConfiguration
{
    public static void AddPageReading(this IServiceCollection services)
    {
        services.AddPageJobOwner();
        services.AddSingleton<IPageStore>(sp => sp.GetRequiredService<PageStore>());
        services.AddPageFetching();
        services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<PageFetcher>());
        services.AddSingleton<PageReceiver>();
        services.AddSingleton<IReceivedPages>(sp => sp.GetRequiredService<PageReceiver>());
        services.AddSingleton<IPageSubmission>(sp => sp.GetRequiredService<PageReceiver>());
    }

    /// <summary>A page's fetch and reading, whatever keeps the page: the <see cref="IPageStore"/> is the caller's to register.</summary>
    public static void AddPageFetching(this IServiceCollection services)
    {
        services.AddSingleton(sp => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync,
            turns: sp.GetService<ISiteTurns>()));
        services.AddSingleton<IPublicPages, WebPages>();
        services.AddSingleton<PageReader>();
        services.AddSingleton<PageFetcher>();
    }

    /// <summary>The page store as the job store's owner alone: a host that keeps no page now may hold pages kept before, whose
    /// dead FETCH_PAGE jobs still fail them (pipeline-api-and-batch.md#sql-catalog).</summary>
    public static void AddPageJobOwner(this IServiceCollection services)
    {
        services.AddSingleton<PageStore>();
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<PageStore>());
    }
}
