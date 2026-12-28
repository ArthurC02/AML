using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    private static List<PlacedEvent> Events(NewsText news, EventOwners owners)
    {
        var (events, left) = (new List<PlacedEvent>(), EventTriggers.MaxTriggers);
        foreach (var sentence in news.Sentences().TakeWhile(_ => left > 0 && events.Count < MaxEvents))
        {
            var told = owners.In(sentence).Take(left).ToList();
            left -= told.Count;
            events.AddRange(told.GroupBy(t => (t.Trigger.Type, t.Whose, t.Certainty)).SelectMany(g => OnePerOwner([.. g], new(told, owners))));
        }
        return [.. events.Take(MaxEvents)];
    }

    private static IEnumerable<PlacedEvent> OnePerOwner(List<Telling> told, SentenceAmounts amounts)
    {
        var read = Event(told, amounts.Of(told));
        var (at, evidence) = (told[0].Clause.Sentence.TextStart, told.ConvertAll(t => t.Evidence));
        if (amounts.Owners.Blank(told[0]) is { } blank) return [new(read with { ActorBlank = blank }, at, evidence)];
        return told[0].Owners.Select(o => new PlacedEvent(read with { Actor = amounts.Owners.ShownAs(o), ActorMatch = o.Match }, at, evidence));
    }

    private static NewsEvent Event(List<Telling> told, string? amount)
    {
        var ((clause, trigger, _, certainty, _), type) = (told[0], told[0].Trigger.Type);
        var sentence = clause.Sentence;
        var (own, dated, all, offences) = (clause.Slots, clause.Dated(trigger), sentence.Slots, sentence.Offences);
        return new NewsEvent(type, certainty, sentence.Source(clause.Start + trigger.At), Actor: null, ActorMatch: null, ActorBlank: null,
            dated.Date, dated.DateValue, own.Agency ?? all.Agency, [.. offences.Select(o => o.Word)], [.. offences.Select(o => o.Category).OfType<string>().Distinct(StringComparer.Ordinal)],
            amount,
            type == NewsEventType.Conviction ? all.Penalty : null,
            type == NewsEventType.Indictment ? own.RequestedPenalty ?? all.RequestedPenalty : null,
            type is NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.NonIndictment && certainty == NewsCertainty.Stated && all.Final,
            sentence.Quote);
    }
}
