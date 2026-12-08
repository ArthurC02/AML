using System.Net;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Ports;
using Aml.Infra.Search;
using Aml.Services;

namespace Aml.Api;

/// <summary>The grounding search in the one-application mode (external-sources.md#grounding-search-source-3): Search:MaxQueries,
/// Search:AllowedHosts, Search:TimeoutSeconds, Search:MaxWaitMinutes, and the provider, Search:Provider with Search:Gemini:ApiKey,
/// Search:Gemini:Model and Search:Gemini:BaseUrl. No provider set: POST /api/cases/{caseId}/searches answers SEARCH_NOT_CONFIGURED.</summary>
internal static partial class SearchConfiguration
{
    public static void AddWebSearch(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("Search");
        var options = new SearchOptions
        {
            MaxQueries = section.GetValue<int?>("MaxQueries") ?? 4,
            AllowedHosts = section.GetSection("AllowedHosts").Get<string[]>() ?? [],
            Timeout = TimeSpan.FromSeconds(section.GetValue<double?>("TimeoutSeconds") ?? 10),
            MaxWait = TimeSpan.FromMinutes(section.GetValue<double?>("MaxWaitMinutes") ?? 60),
        };
        options.Validate();
        if (GeminiWebSearch.Settings(section["Provider"], section["Gemini:ApiKey"], section["Gemini:Model"], section["Gemini:BaseUrl"]) is { } gemini)
        {
            // The factory's own request log lines are left out (they would name each redirect link); nothing of a call is logged.
            services.AddHttpClient(GeminiWebSearch.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => GeminiWebSearch.Handler(Dns.GetHostAddressesAsync))
                .RemoveAllLoggers();
            services.AddSingleton<IWebSearch>(sp => new GeminiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient(GeminiWebSearch.HttpClientName),
                gemini, Dns.GetHostAddressesAsync, sp.GetRequiredService<TimeProvider>()));
        }
        // Each run's state is logged by its search id, status and counts: never a query text or a name.
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new SearchService(sp.GetRequiredService<ISearchStore>(), sp.GetRequiredService<ICaseStore>(), sp.GetRequiredService<CaseService>(),
                sp.GetRequiredService<IReceivedPages>(), sp.GetRequiredService<Func<IReadOnlyDictionary<string, string>, CaseInput>>(), options,
                sp.GetRequiredService<TimeProvider>(), sp.GetService<IWebSearch>(), (id, status, sent, kept) => Changed(logger, id, status, sent, kept));
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesKept} pages kept")]
    private static partial void Changed(ILogger logger, string searchId, SearchRunStatus status, int queriesSent, int pagesKept);
}
