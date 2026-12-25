using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Infra.Jobs;
using Aml.Infra.Search.Persistence;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Api.Search;

/// <summary>Over the <see cref="IGroundingSearch"/> composed before it; none: POST /api/v1/cases/{caseId}/searches answers SEARCH_NOT_CONFIGURED.</summary>
internal static partial class SearchRunConfiguration
{
    public static void AddSearchRuns(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var section = configuration.GetSection("Search");
        var options = new SearchOptions
        {
            MaxQueries = section.GetValue<int?>("MaxQueries") ?? 4,
            MaxWait = TimeSpan.FromMinutes(section.GetValue<double?>("MaxWaitMinutes") ?? 60),
            PageWait = TimeSpan.FromSeconds(section.GetValue<double?>("PageWaitSeconds") ?? 30),
        };
        options.Validate(batchOptions, searches: configuration["Platform:Url"] is { Length: > 0 } || section["Provider"] is { Length: > 0 });
        services.AddSingleton<SearchStore>();
        services.AddSingleton<ISearchStore>(sp => sp.GetRequiredService<SearchStore>());
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<SearchStore>());
        services.AddSingleton(sp => new KeptPages(sp.GetRequiredService<IReceivedPages>(), options, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new SearchService(sp.GetRequiredService<ISearchStore>(), options, sp.GetRequiredService<TimeProvider>(), sp.GetService<IGroundingSearch>(),
                (id, status, sent, kept) => Changed(logger, id, status, sent, kept));
        });
    }

    private static void Changed(ILogger logger, SearchId searchId, SearchRunStatus status, int queriesSent, int pagesKept)
    {
        var text = searchId.ToString();
        LogChanged(logger, text, status, queriesSent, pagesKept);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesKept} pages kept")]
    private static partial void LogChanged(ILogger logger, string searchId, SearchRunStatus status, int queriesSent, int pagesKept);
}
