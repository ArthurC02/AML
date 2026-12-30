using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Infra.Jobs;
using Aml.Infra.Search.Persistence;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Api.Search;

internal static partial class SearchRunConfiguration
{
    public static void AddSearchRuns(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var section = configuration.GetSection("Search");
        var options = new SearchOptions();
        options = options with
        {
            MaxQueries = section.GetValue<int?>("MaxQueries") ?? options.MaxQueries,
            MaxWait = TimeSpan.FromMinutes(section.GetValue<double?>("MaxWaitMinutes") ?? options.MaxWait.TotalMinutes),
            DocumentWait = TimeSpan.FromSeconds(section.GetValue<double?>("DocumentWaitSeconds") ?? options.DocumentWait.TotalSeconds),
        };
        var searches = configuration["Platform:Url"] is { Length: > 0 } || section["Provider"] is { Length: > 0 };
        options.Validate(batchOptions, searches);
        services.AddSingleton<SearchStore>();
        services.AddSingleton<ISearchStore>(sp => sp.GetRequiredService<SearchStore>());
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<SearchStore>());
        if (searches) services.AddSearch(options);
    }

    private static void AddSearch(this IServiceCollection services, SearchOptions options)
    {
        services.AddSingleton(sp => new HeldDocuments(sp.GetRequiredService<IPublicDocuments>(), options, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<SearchService>>();
            return new SearchService(sp.GetRequiredService<ISearchStore>(), options, sp.GetRequiredService<SourceWait>(), sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IGroundingSearch>(),
                progress => LogChanged(logger, progress.SearchId, progress.Status, progress.QueriesSent, progress.PagesAllowed));
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesAllowed} pages allowed")]
    private static partial void LogChanged(ILogger logger, SearchId searchId, SearchRunStatus status, int queriesSent, int pagesAllowed);
}
