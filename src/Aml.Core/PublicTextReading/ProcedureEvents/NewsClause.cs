using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class NewsClause(NewsSentence sentence, int start, string blanked)
{
    private EventSlots? _slots;
    private int? _modalEnd;
    private bool? _hasPronoun;

    public NewsSentence Sentence => sentence;
    public int Start => start;
    public int End => start + blanked.Length;
    public string Blanked => blanked;
    public required bool UnderCondition { get; init; }
    public int ModalEnd => _modalEnd ??= SentenceText.FirstModalEnd(blanked);
    public bool HasPronoun => _hasPronoun ??= EventActors.Pronoun().IsMatch(blanked);
    public EventSlots Slots => _slots ??= EventSlots.Of(sentence.News.Text.Substring(start, blanked.Length), sentence.News.PublishedOn, sentence.News.LatestYear);

    public List<(NewsEventType Type, Match Match)> Triggers() => EventTriggers.Placed(blanked);
}
