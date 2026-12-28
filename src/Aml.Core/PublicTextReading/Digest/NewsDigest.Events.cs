using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    private static List<(NewsEvent Event, int At)> Events(NewsText news, EventActors actors) =>
        [.. news.Sentences().SelectMany(s => s.Clauses())
            .SelectMany(c => EventTriggers.Placed(c.Blanked), (c, t) => (Clause: c, Trigger: t))
            .Take(EventTriggers.MaxTriggers).Select(x => Event(x.Clause, x.Trigger, actors))
            .OfType<(NewsEvent, int)>().Take(MaxEvents)];

    private static (NewsEvent Event, int At)? Event(NewsClause clause, (NewsEventType Type, Match Match) trigger, EventActors actors)
    {
        var (type, m) = trigger;
        var (sentence, at) = (clause.Sentence, clause.Start + m.Index);
        var actor = actors.Of(clause, at);
        var certainty = EventCertainty.Of(clause, m);
        if (!sentence.Seen.Add((type, actor?.Key, certainty))) return null;
        var (own, all, offences) = (clause.Slots, sentence.Slots, sentence.Offences);
        var read = new NewsEvent(type, certainty, EventAttribution.Source(sentence.News.Blanked, sentence.Start, at), actor is null ? null : actors.ShownAs(actor), actor?.Match,
            own.Date, own.DateValue, own.Agency ?? all.Agency, [.. offences.Select(o => o.Word)], [.. offences.Select(o => o.Category).OfType<string>().Distinct(StringComparer.Ordinal)],
            own.Amount ?? all.Amount,
            type == NewsEventType.Conviction ? all.Penalty : null,
            type == NewsEventType.Indictment ? own.RequestedPenalty ?? all.RequestedPenalty : null,
            type is NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.NonIndictment && certainty == NewsCertainty.Stated && all.Final,
            Quote(sentence.Text));
        return (read, sentence.Start + (sentence.Text.Length - sentence.Text.TrimStart().Length));
    }

    private static string Quote(string sentence)
    {
        var s = sentence.Trim();
        return s.Length <= MaxQuote ? s : TextCharacters.Head(s, MaxQuote) + "…";
    }
}
