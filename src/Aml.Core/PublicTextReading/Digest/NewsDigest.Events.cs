using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    private static List<PlacedEvent> Events(NewsText news, EventOwners owners)
    {
        var (events, left) = (new List<PlacedEvent>(), EventTriggers.MaxTriggers);
        foreach (var sentence in news.Sentences().TakeWhile(_ => left > 0 && events.Count < MaxEvents))
        {
            var steps = SaidStep.In(sentence, owners, owners.Marked).Where(step => step.IsEvent).Take(left).ToList();
            left -= steps.Count;
            var amounts = new SentenceAmounts(steps.ConvertAll(step => step.Told), owners);
            events.AddRange(steps.GroupBy(s => (s.Told.Trigger.Type, s.Told.Whose, s.Told.Certainty)).SelectMany(g => OnePerOwner([.. g], amounts)));
        }
        return [.. events.Take(MaxEvents)];
    }

    private static IEnumerable<PlacedEvent> OnePerOwner(List<SaidStep> steps, SentenceAmounts amounts)
    {
        var told = steps.ConvertAll(step => step.Told);
        var read = Event(told, amounts.Of(told)) with { ProcedureStates = ProcedureStates(steps) };
        var placed = new PlacedEvent(read, told[0].Clause.Sentence.TextStart) { Steps = told.ConvertAll(t => t.At) };
        if (amounts.Owners.Blank(told[0]) is { } blank) return [placed with { Event = read with { ActorBlank = blank } }];
        return told[0].Owners.Select(o => placed with { Event = read with { Actor = amounts.Owners.ShownAs(o), ActorMatch = o.Match } });
    }

    private static List<ProcedureState>? ProcedureStates(List<SaidStep> steps)
    {
        var states = steps.Where(step => step.OfCustody).Select(step => step.State).Distinct().ToList();
        if (states.Count == 0) return null;
        return states.Exists(state => state != ProcedureState.Unstated) ? states.FindAll(state => state != ProcedureState.Unstated) : states;
    }

    private static NewsEvent Event(List<Telling> told, string? amount)
    {
        var ((clause, trigger, _, certainty), type) = (told[0], told[0].Trigger.Type);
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
