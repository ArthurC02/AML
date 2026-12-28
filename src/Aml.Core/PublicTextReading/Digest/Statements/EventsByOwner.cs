using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest.Statements;

internal sealed class EventsByOwner(IReadOnlyList<NewsEvent> events)
{
    public List<NewsEvent> OfThePerson { get; } = Fullest(events.Where(e => e.IsOfThePerson));

    public List<IGrouping<string, NewsEvent>> OfOthers { get; } =
        [.. Fullest(events.Where(e => e.Actor is not null && !e.IsOfThePerson)).GroupBy(e => e.Actor!, StringComparer.Ordinal)];

    public List<NewsEvent> Unresolved { get; } = OfNobody(events, NewsActorBlank.Unresolved);

    public List<NewsEvent> NotNamed { get; } = OfNobody(events, NewsActorBlank.NotNamed);

    public IEnumerable<NewsEvent> Of(NewsPerson person) =>
        person.Match == NewsMatch.ProfileName ? OfThePerson : OfOthers.Where(o => o.Key == person.Name).SelectMany(o => o);

    public List<NewsEvent> BesideThePerson(List<NewsEvent> ofNobody) => ofNobody.FindAll(e => !OfThePerson.Exists(own => own.Quote == e.Quote));

    public static List<NewsEvent> Fullest(IEnumerable<NewsEvent> events)
    {
        var told = events.ToList();
        var kept = told.Where((e, i) => !told.Where((other, j) => j != i && other.Covers(e) && (j < i || !e.Covers(other))).Any()).ToList();
        return kept.TrueForAll(e => e.DateValue is not null) ? [.. kept.OrderBy(e => e.DateValue!.Value.LatestDay)] : kept;
    }

    private static List<NewsEvent> OfNobody(IReadOnlyList<NewsEvent> events, NewsActorBlank blank) =>
        [.. events.Where(e => e.ActorBlank == blank).DistinctBy(e => (e.Type, e.Certainty, e.Quote))];
}
