using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class NewsClause(NewsSentence sentence, string text, int start, string blanked, bool underCondition, PartialDate? published, int? latestYear)
{
    private EventSlots? _slots;
    private int? _modalEnd;
    private bool? _hasPronoun;

    public NewsSentence Sentence => sentence;
    public int Start => start;
    public int Length => blanked.Length;
    public string Blanked => blanked;
    public bool UnderCondition => underCondition;
    public int ModalEnd => _modalEnd ??= SentenceText.FirstModalEnd(blanked);
    public bool HasPronoun => _hasPronoun ??= EventActor.Pronoun().IsMatch(blanked);
    public EventSlots Slots => _slots ??= EventSlots.Of(EventSlots.Head(text.Substring(start, blanked.Length)), published, latestYear, withOffences: false);

    public List<(NewsEventType Type, Match Match)> Triggers() => EventTriggers.Placed(blanked);
}
