using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public static partial class NewsDigests
{
    // Linear in the text: slots are read once, each actor found by a binary search over the mentions, MaxTriggers in all.
    private static List<NewsEvent> Events(string text, string blanked, List<Mention> mentions, Dictionary<string, string> shownAs, PartialDate? published,
        int? latestYear, List<int> at)
    {
        var events = new List<NewsEvent>();
        using var triggers = SentenceText.Spans(blanked, 0, blanked.Length, SentenceText.SentenceEnds).Where(x => x.Length > 0)
            .SelectMany(x => new NewsSentence(text, blanked, x.Start, x.Length, published, latestYear).Clauses())
            .SelectMany(c => c.Triggers(), (c, t) => (Clause: c, t.Type, t.Match))
            .Take(EventTriggers.MaxTriggers).GetEnumerator();
        // The count is checked before the next trigger is read, so no clause past the last event is read.
        while (events.Count < MaxEvents && triggers.MoveNext())
            AddEvent(events, at, blanked, mentions, shownAs, triggers.Current);
        return events;
    }

    private static void AddEvent(List<NewsEvent> events, List<int> at, string blanked, List<Mention> mentions, Dictionary<string, string> shownAs,
        (NewsClause Clause, NewsEventType Type, Match Match) trigger)
    {
        var (clause, type, m) = trigger;
        var sentence = clause.Sentence;
        var actor = EventActor.Of(mentions, sentence.Start, clause.Start, clause.Length, clause.Start + m.Index, clause.HasPronoun);
        var certainty = EventCertainty.Of(clause.Blanked, m, clause.ModalEnd, clause.UnderCondition);
        if (!sentence.Seen.Add((type, actor?.Key, certainty))) return;
        // A date belongs to its own clause; the penalty, probation and finality run over clauses, so they come from the sentence.
        // ponytail: two people sentenced in one sentence share its penalties; split by clause if that shows up.
        var (own, all) = (clause.Slots, sentence.Slots);
        events.Add(new NewsEvent(type, certainty, EventAttribution.Source(blanked, sentence.Start, clause.Start + m.Index), actor is null ? null : shownAs[actor.Key], actor?.Match,
            own.Date, own.DateValue, own.Agency ?? all.Agency, all.Offences, all.Categories, own.Amount ?? all.Amount,
            type == NewsEventType.Conviction ? all.Penalty : null,
            type == NewsEventType.Indictment ? own.RequestedPenalty ?? all.RequestedPenalty : null,
            type is NewsEventType.Conviction or NewsEventType.Acquittal or NewsEventType.NonIndictment && certainty == NewsCertainty.Stated && all.Final,
            Quote(sentence.Text)));
        at.Add(sentence.Start + (sentence.Text.Length - sentence.Text.TrimStart().Length)); // where the quote starts: Quote trims the sentence
    }

    private static string Quote(string sentence)
    {
        var s = sentence.Trim();
        return s.Length <= MaxQuote ? s : TextCharacters.Head(s, MaxQuote) + "…";
    }
}
