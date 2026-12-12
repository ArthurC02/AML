using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading;

/// <summary>Slots read once, when an event first needs them; one event per type, actor and certainty.</summary>
internal sealed class NewsSentence(string text, string blanked, int start, int length, PartialDate? published, int? latestYear)
{
    private string? _text;
    private EventSlots? _slots;
    private HashSet<(NewsEventType, string?, NewsCertainty)>? _seen;

    public int Start => start;
    public string Text => _text ??= text.Substring(start, length);
    public EventSlots Slots => _slots ??= EventSlots.Of(EventSlots.Head(Text), published, latestYear, withOffences: true);
    public HashSet<(NewsEventType, string?, NewsCertainty)> Seen => _seen ??= [];

    public IEnumerable<NewsClause> Clauses()
    {
        var conditional = false;
        foreach (var (c, cl) in StageText.Spans(blanked, start, length, StageText.ClauseEnds).Where(x => x.Length > 0))
        {
            var clause = blanked.Substring(c, cl);
            conditional = EventCertainty.UnderCondition(conditional, clause);
            yield return new NewsClause(this, text, c, clause, conditional, published, latestYear);
        }
    }
}
