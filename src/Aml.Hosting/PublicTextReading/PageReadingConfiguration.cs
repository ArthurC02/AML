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

    public static void AddPageFetching(this IServiceCollection services)
    {
        services.AddSingleton(sp => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync,
            turns: sp.GetService<ISiteTurns>()));
        services.AddSingleton<IPublicPages, WebPages>();
        services.AddSingleton<PageReader>();
        services.AddSingleton<PageFetcher>();
    }

    public static void AddPageJobOwner(this IServiceCollection services)
    {
        services.AddSingleton<PageStore>();
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<PageStore>());
    }
}
