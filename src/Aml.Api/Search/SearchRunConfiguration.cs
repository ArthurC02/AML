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
        var options = new SearchOptions
        {
            MaxQueries = section.GetValue<int?>("MaxQueries") ?? 4,
            MaxWait = TimeSpan.FromMinutes(section.GetValue<double?>("MaxWaitMinutes") ?? 60),
            DocumentWait = TimeSpan.FromSeconds(section.GetValue<double?>("DocumentWaitSeconds") ?? 30),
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
            return new SearchService(sp.GetRequiredService<ISearchStore>(), options, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IGroundingSearch>(),
                progress => Changed(logger, progress));
        });
    }

    private static void Changed(ILogger logger, SearchProgress progress)
    {
        var text = progress.SearchId.ToString();
        LogChanged(logger, text, progress.Status, progress.QueriesSent, progress.PagesAllowed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Search {SearchId}: {Status}, {QueriesSent} queries sent, {PagesAllowed} pages allowed")]
    private static partial void LogChanged(ILogger logger, string searchId, SearchRunStatus status, int queriesSent, int pagesAllowed);
}
