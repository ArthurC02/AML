using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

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
        var unresolved = UnresolvedByQuote(TextFolding.ForReading(news.Text));
        if (unresolved.Count > 0) lines.Add(NewsSummaryWords.ActorEvents(NewsSummaryWords.Unresolved, QuotedOnce(unresolved), cite));
        if (Events.Count == 0) lines.Add(NewsSummaryWords.NoEvents);
        return lines;
    }

    private List<List<NewsEvent>> UnresolvedByQuote(string text) =>
        [.. Events.Index().Where(e => e.Item.ActorBlank == NewsActorBlank.Unresolved)
            .GroupBy(e => IsWrittenOnce(e.Item.Quote, text) ? (e.Item.Quote, -1) : ("", e.Index), e => e.Item).Select(told => told.ToList())];

    private static bool IsWrittenOnce(string quote, string text) =>
        quote.Length > 0 && !quote.EndsWith('…') && text.IndexOf(quote, StringComparison.Ordinal) is >= 0 and var at && at == text.LastIndexOf(quote, StringComparison.Ordinal);

    private static IEnumerable<string> QuotedOnce(List<List<NewsEvent>> groups)
    {
        var shown = groups.Take(MaxPhrases).Select(told => NewsSummaryWords.Quoted(string.Join("、", told.Select(e => e.Phrase())), told[0].Quote));
        return groups.Skip(MaxPhrases).Sum(told => told.Count) is > 0 and var left ? shown.Append(NewsSummaryWords.MoreUnresolved(left)) : shown;
    }

    private static string? ActorLine(string actor, IEnumerable<NewsEvent> events, string cite)
    {
        var own = events.DistinctBy(e => (e.Type, e.Certainty)).Take(MaxPhrases).ToList();
        if (own.Count == 0) return null;
        if (own.TrueForAll(e => e.DateValue is not null)) own = [.. own.OrderBy(e => e.DateValue!.Value.LatestDay)];
        return NewsSummaryWords.ActorEvents(actor, own.Select(e => e.Phrase()), cite);
    }
}
