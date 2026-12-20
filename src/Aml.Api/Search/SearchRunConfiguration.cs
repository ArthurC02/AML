using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Api.Search;

/// <summary>Over the <see cref="IWebSearch"/> composed before it; none: POST /api/cases/{caseId}/searches answers SEARCH_NOT_CONFIGURED.</summary>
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
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new KeptPages(sp.GetRequiredService<IReceivedPages>(), options, sp.GetRequiredService<TimeProvider>(), (id, error) => NotReleased(logger, id.ToString(), error));
        });
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new SearchService(sp.GetRequiredService<ISearchStore>(), sp.GetRequiredService<KeptPages>(), options,
                sp.GetRequiredService<TimeProvider>(), sp.GetService<IWebSearch>(), (id, status, sent, kept) => Changed(logger, id, status, sent, kept));
        });
    }

    private static void Changed(ILogger logger, SearchId searchId, SearchRunStatus status, int queriesSent, int pagesKept)
    {
        var text = searchId.ToString();
        LogChanged(logger, text, status, queriesSent, pagesKept);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesKept} pages kept")]
    private static partial void LogChanged(ILogger logger, string searchId, SearchRunStatus status, int queriesSent, int pagesKept);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Search {SearchId}: its pages were not released ({Error}); the one-day bound removes them")]
    private static partial void NotReleased(ILogger logger, string searchId, string error);
}
