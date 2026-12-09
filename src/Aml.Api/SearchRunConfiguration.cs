using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Services;

namespace Aml.Api;

/// <summary>The search runs on the bank host, in either mode (external-sources.md#grounding-search-source-3): the
/// <see cref="SearchService"/> with Search:MaxQueries, Search:AllowedHosts, Search:MaxWaitMinutes and Search:PageWaitSeconds, over the
/// <see cref="IWebSearch"/> composed before it (the platform's searchWeb client with Platform:Url, else this host's own
/// provider, Aml.Hosting.WebSearchConfiguration), and its log line. None composed: POST /api/cases/{caseId}/searches answers
/// SEARCH_NOT_CONFIGURED.</summary>
internal static partial class SearchRunConfiguration
{
    public static void AddSearchRuns(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var section = configuration.GetSection("Search");
        var options = new SearchOptions
        {
            MaxQueries = section.GetValue<int?>("MaxQueries") ?? 4,
            AllowedHosts = section.GetSection("AllowedHosts").Get<string[]>() ?? [],
            MaxWait = TimeSpan.FromMinutes(section.GetValue<double?>("MaxWaitMinutes") ?? 60),
            PageWait = TimeSpan.FromSeconds(section.GetValue<double?>("PageWaitSeconds") ?? 30),
        };
        options.Validate(batchOptions.Timeout);
        // Each run's state is logged by its search id, status and counts: never a query text or a name.
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new SearchService(sp.GetRequiredService<ISearchStore>(), sp.GetRequiredService<ICaseStore>(), sp.GetRequiredService<CaseService>(),
                sp.GetRequiredService<IReceivedPages>(), sp.GetRequiredService<Func<IReadOnlyDictionary<string, string>, CaseInput>>(), options,
                sp.GetRequiredService<TimeProvider>(), sp.GetService<IWebSearch>(), (id, status, sent, kept) => Changed(logger, id, status, sent, kept),
                (id, error) => NotReleased(logger, id, error));
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesKept} pages kept")]
    private static partial void Changed(ILogger logger, string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Search {SearchId}: its pages were not released ({Error}); the one-day bound removes them")]
    private static partial void NotReleased(ILogger logger, string searchId, string error);
}
