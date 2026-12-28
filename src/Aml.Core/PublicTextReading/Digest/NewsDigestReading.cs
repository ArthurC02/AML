using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record NewsDigestReading(IReadOnlyList<NewsPerson> People, IReadOnlyList<NewsEvent> Events, NewsModelReadout? Model = null, ArticleFactsReading? ArticleFacts = null)
{
    private const int MaxPhrases = 8;

    public NewsDigest Cite(NewsItem news, string sourceRef) => new(sourceRef, People, Events, Summary(news, sourceRef.Length > 0 ? $"[{sourceRef}]" : ""), Model, ArticleFacts);

    private List<string> Summary(NewsItem news, string cite)
    {
        var lines = new List<string> { NewsSummaryWords.Reported(news, cite) };
        if (People.Count > 0) lines.Add(NewsSummaryWords.People(People.Select(p => p.Label())));
        var actors = People.Select(p => p.Name).Concat(Events.Select(e => e.Actor).OfType<string>()).Distinct(StringComparer.Ordinal);
        lines.AddRange(actors.Select(actor => ActorLine(actor, Events.Where(e => e.Actor == actor), cite)).OfType<string>());
        if (ActorLine(NewsSummaryWords.NotNamed, Events.Where(e => e.ActorBlank == NewsActorBlank.NotNamed), cite) is { } notNamed) lines.Add(notNamed);
        var unresolved = Events.Where(e => e.ActorBlank == NewsActorBlank.Unresolved).Take(MaxPhrases).ToList();
        if (unresolved.Count > 0) lines.Add(NewsSummaryWords.ActorEvents(NewsSummaryWords.Unresolved, unresolved.Select(e => NewsSummaryWords.Quoted(e.Phrase(), e.Quote)), cite));
        if (Events.Count == 0) lines.Add(NewsSummaryWords.NoEvents);
        return lines;
    }

    private static string? ActorLine(string actor, IEnumerable<NewsEvent> events, string cite)
    {
        var own = events.DistinctBy(e => (e.Type, e.Certainty)).Take(MaxPhrases).ToList();
        if (own.Count == 0) return null;
        if (own.TrueForAll(e => e.DateValue is not null)) own = [.. own.OrderBy(e => e.DateValue!.Value.LatestDay)];
        return NewsSummaryWords.ActorEvents(actor, own.Select(e => e.Phrase()), cite);
    }
}
