using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record NewsDigestReading(IReadOnlyList<NewsPerson> People, IReadOnlyList<NewsEvent> Events, NewsModelReadout? Model = null, ArticleFactsReading? ArticleFacts = null)
{
    private const int MaxPhrases = 8;

    public NewsDigest Cite(NewsItem news, string sourceRef)
    {
        var unresolved = UnresolvedQuote.In(Events, news.Written);
        var digest = new NewsDigest(sourceRef, People, Events, [], Model, ArticleFacts,
            UnresolvedPassages: ReviewPassage.Of(unresolved, Events, news.Written), RefusalsToCheck: RefusalToCheck.In(Events, news.Written));
        return digest with { Summary = Summary(news, digest, unresolved) };
    }

    private List<string> Summary(NewsItem news, NewsDigest digest, IReadOnlyList<UnresolvedQuote> unresolved)
    {
        var cite = digest.SourceRef.Length > 0 ? $"[{digest.SourceRef}]" : "";
        var lines = new List<string> { NewsSummaryWords.Reported(news, cite) };
        var events = Events.WithOverturned().WithVacated(People);
        if (People.Count > 0) lines.Add(NewsSummaryWords.People(People.Select(p => p.Label())));
        var actors = People.Select(p => p.Name).Concat(Events.Select(e => e.Actor).OfType<string>()).Distinct(StringComparer.Ordinal);
        lines.AddRange(actors.SelectMany(actor => digest.RefusalsOf(actor, actor, cite).Prepend(ActorLine(actor, events.Where(e => e.Actor == actor), cite))).OfType<string>());
        if (ActorLine(NewsSummaryWords.NotNamed, Events.Where(e => e.ActorBlank == NewsActorBlank.NotNamed), cite) is { } notNamed) lines.Add(notNamed);
        if (unresolved.Count > 0) lines.Add(NewsSummaryWords.ActorEvents(NewsSummaryWords.Unresolved, QuotedOnce(unresolved), cite));
        if (Events.Count == 0) lines.Add(NewsSummaryWords.NoEvents);
        return lines;
    }

    private IEnumerable<string> QuotedOnce(IReadOnlyList<UnresolvedQuote> quotes)
    {
        var shown = quotes.Take(MaxPhrases).Select(quote => NewsSummaryWords.Quoted(string.Join("、", quote.Rows.Select(row => Events[row].Phrase())), quote.Place?.Text ?? Events[quote.Rows[0]].Quote));
        return quotes.Skip(MaxPhrases).Sum(quote => quote.Rows.Count) is > 0 and var left ? shown.Append(NewsSummaryWords.MoreUnresolved(left)) : shown;
    }

    private static string? ActorLine(string actor, IEnumerable<NewsEvent> events, string cite)
    {
        var told = events.DistinctBy(e => (e.Type, e.Certainty, e.Overturned, e.Vacated, e.ReleaseWord, string.Join('|', e.StatesTold))).ToList();
        var kinds = told.Select(e => (e.Type, e.Certainty)).Distinct().Take(MaxPhrases).ToHashSet();
        var carriedOut = told.FindAll(e => e.StatesTold.Contains(ProcedureState.Executed)).ConvertAll(e => e.Type);
        var own = NewsEvent.InDateOrder(told.FindAll(e => kinds.Contains((e.Type, e.Certainty)) && !(e.IsUnstated && carriedOut.Contains(e.Type))));
        return own.Count == 0 ? null : NewsSummaryWords.ActorEvents(actor, own.Select(e => e.Phrase()).Distinct(StringComparer.Ordinal), cite);
    }
}
