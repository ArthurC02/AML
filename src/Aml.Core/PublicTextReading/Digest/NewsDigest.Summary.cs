using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    // Fixed sentence patterns (Reiter & Dale); nothing is reworded or added.
    private static List<string> Summary(NewsItem news, string sourceRef, IReadOnlyList<NewsPerson> people, IReadOnlyList<NewsEvent> events)
    {
        var cite = sourceRef.Length > 0 ? $"[{sourceRef}]" : "";
        var lines = new List<string> { NewsSummaryWords.Reported(news.Publisher, news.PublishedOn, news.Title, cite) };
        if (people.Count > 0) lines.Add(NewsSummaryWords.People(people.Select(PersonLabel)));
        // The people in their order, then any actor past the people cap, then events with nobody named.
        var actors = people.Select(p => p.Name).Concat(events.Select(e => e.Actor).OfType<string>()).Distinct(StringComparer.Ordinal).Select(a => (string?)a).Append(null);
        lines.AddRange(actors.Select(actor => ActorLine(actor, events, cite)).OfType<string>());
        if (events.Count == 0) lines.Add(NewsSummaryWords.NoEvents);
        return lines;
    }

    private static string? ActorLine(string? actor, IReadOnlyList<NewsEvent> events, string cite)
    {
        var own = events.Where(e => e.Actor == actor).DistinctBy(e => (e.Type, e.Certainty)).Take(MaxPhrases).ToList();
        if (own.Count == 0) return null;
        if (own.TrueForAll(e => e.DateValue is not null)) own = [.. own.OrderBy(e => e.DateValue!.Value.LatestDay)];
        return NewsSummaryWords.ActorEvents(actor, own.Select(Phrase), cite);
    }

    private static string PersonLabel(NewsPerson p)
    {
        var notes = new List<string>();
        if (p.Match == NewsMatch.ProfileName) notes.Add(NewsSummaryWords.ProfileName);
        if (p.Match == NewsMatch.ProfileSurname) notes.Add(NewsSummaryWords.ProfileSurname);
        notes.AddRange(p.Roles);
        return NewsSummaryWords.Person(p.Name, notes);
    }

    private static string Phrase(NewsEvent e)
    {
        var verb = NewsSummaryWords.Verb(e.Certainty, e.Type);
        var extra = new List<string>();
        if (e.Offences.Count > 0) extra.Add(NewsSummaryWords.Offences(e.Offences));
        if (e.Amount is { } amount) extra.Add(amount);
        if (e.Penalty is { } penalty) extra.Add(penalty);
        if (e.RequestedPenalty is { } asked) extra.Add(NewsSummaryWords.RequestedPenalty(asked));
        if (e.Final) extra.Add(NewsSummaryWords.Final);
        if (NewsSummaryWords.Source(e.Source) is { } source) extra.Add(source);
        var date = e.DateValue?.ToString() ?? e.Date;
        return NewsSummaryWords.Phrase(date, e.Agency, verb, extra);
    }
}
