using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NewsModels;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record NewsDigestReading(IReadOnlyList<NewsPerson> People, IReadOnlyList<NewsEvent> Events, NewsModelReadout? Model = null)
{
    private const int MaxPhrases = 8;

    public NewsDigest Cite(NewsItem news, string sourceRef) => new(sourceRef, People, Events, Summary(news, sourceRef.Length > 0 ? $"[{sourceRef}]" : ""), Model);

    private List<string> Summary(NewsItem news, string cite)
    {
        var lines = new List<string> { NewsSummaryWords.Reported(news, cite) };
        if (People.Count > 0) lines.Add(NewsSummaryWords.People(People.Select(p => p.Label())));
        var actors = People.Select(p => p.Name).Concat(Events.Select(e => e.Actor).OfType<string>()).Distinct(StringComparer.Ordinal).Select(a => (string?)a).Append(null);
        lines.AddRange(actors.Select(actor => ActorLine(actor, cite)).OfType<string>());
        if (Events.Count == 0) lines.Add(NewsSummaryWords.NoEvents);
        return lines;
    }

    private string? ActorLine(string? actor, string cite)
    {
        var own = Events.Where(e => e.Actor == actor).DistinctBy(e => (e.Type, e.Certainty)).Take(MaxPhrases).ToList();
        if (own.Count == 0) return null;
        if (own.TrueForAll(e => e.DateValue is not null)) own = [.. own.OrderBy(e => e.DateValue!.Value.LatestDay)];
        return NewsSummaryWords.ActorEvents(actor, own.Select(e => e.Phrase()), cite);
    }
}
