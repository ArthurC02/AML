using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class NewsSentence(NewsText news, int start, int length)
{
    private string? _text;
    private EventSlots? _slots;
    private List<(string Word, string? Category)>? _offences;
    private HashSet<(NewsEventType, string?, NewsCertainty)>? _seen;

    public NewsText News => news;
    public int Start => start;
    public string Text => _text ??= news.Text.Substring(start, length);
    public EventSlots Slots => _slots ??= EventSlots.Of(Text, news.PublishedOn, news.LatestYear);
    public List<(string Word, string? Category)> Offences => _offences ??= OffenceWords.Read(TextCharacters.Head(Text, EventSlots.MaxText));
    public HashSet<(NewsEventType, string?, NewsCertainty)> Seen => _seen ??= [];

    public IEnumerable<NewsClause> Clauses()
    {
        var conditional = false;
        var sentence = news.Blanked.Substring(start, length);
        foreach (var (at, size) in SentenceText.Spans(sentence, SentenceText.ClauseEnds).Where(x => x.Length > 0))
        {
            var clause = sentence.Substring(at, size);
            conditional = EventCertainty.UnderCondition(conditional, clause);
            yield return new NewsClause(this, start + at, clause) { UnderCondition = conditional };
        }
    }
}
