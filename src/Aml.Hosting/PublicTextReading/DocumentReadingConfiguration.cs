using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Jobs;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

public static class DocumentReadingConfiguration
{
    public static void AddDocumentReading(this IServiceCollection services)
    {
        services.AddDocumentJobOwner();
        services.AddSingleton<IDocumentStore>(sp => sp.GetRequiredService<DocumentStore>());
        services.AddPageFetching();
        services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<PageFetcher>());
        services.AddSingleton<DocumentReceiver>();
        services.AddSingleton<IPublicDocuments>(sp => sp.GetRequiredService<DocumentReceiver>());
        services.AddSingleton<IDocumentSubmission>(sp => sp.GetRequiredService<DocumentReceiver>());
    }

    public static void AddPageFetching(this IServiceCollection services)
    {
        services.AddSingleton(sp => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync,
            turns: sp.GetService<ISiteTurns>()));
        services.AddSingleton<IWebPages, WebPages>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<DocumentReader>(sp, [.. Judging(sp)]));
        services.AddSingleton<PageFetcher>();
    }

    private static IEnumerable<PageJudging> Judging(IServiceProvider services) =>
        services.GetServices<IPageJudge>().TakeLast(1).Select(judge => ActivatorUtilities.CreateInstance<PageJudging>(services, judge));

    public static void AddDocumentJobOwner(this IServiceCollection services)
    {
        services.AddSingleton<DocumentStore>();
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<DocumentStore>());
    }
}
