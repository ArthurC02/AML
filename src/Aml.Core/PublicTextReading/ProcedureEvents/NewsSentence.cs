using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed class NewsSentence(NewsText news, int start, int length)
{
    public const int CueWindow = 200;
    private const int MaxQuote = 200;

    private string? _text;
    private EventSlots? _slots;
    private List<(string Word, string? Category)>? _offences;
    private HashSet<(NewsEventType, string?, NewsCertainty)>? _told;

    public NewsText News => news;
    public int Start => start;
    public int TextStart => start + Text.Length - Text.TrimStart().Length;
    public string Quote => Text.Trim() is var whole && whole.Length > MaxQuote ? TextCharacters.Head(whole, MaxQuote) + "…" : whole;
    public EventSlots Slots => _slots ??= news.SlotsOf(Text);
    public List<(string Word, string? Category)> Offences => _offences ??= OffenceWords.Read(TextCharacters.Head(Text, EventSlots.MaxText));

    private string Text => _text ??= news.Text.Substring(start, length);

    public bool TellsFirst(NewsEventType type, string? actor, NewsCertainty certainty) => (_told ??= []).Add((type, actor, certainty));

    public IEnumerable<NewsClause> Clauses()
    {
        var conditional = false;
        var sentence = news.Blanked.Substring(start, length);
        foreach (var (at, size) in SentenceText.Spans(sentence, SentenceText.ClauseEnds).Where(x => x.Length > 0))
        {
            var clause = sentence.Substring(at, size);
            var opening = clause.AsSpan().TrimStart();
            conditional = SentenceText.StartsWithAny(opening, EventWords.Conditions) || (conditional && !SentenceText.StartsWithAny(opening, EventWords.Contrasts));
            yield return new NewsClause(this, start + at, clause) { UnderCondition = conditional };
        }
    }

    public NewsSource Source(int trigger)
    {
        var from = Math.Max(start, trigger - CueWindow);
        var before = news.Blanked.AsSpan(from, trigger - from);
        var (cue, source) = (-1, NewsSource.Media);
        foreach (var (words, says) in EventWords.Attributions) (cue, source) = before.LastIndexOf(words, StringComparison.Ordinal) is var at && at > cue ? (at, says) : (cue, source);
        if (cue < 0 || (source == NewsSource.Defence && before[cue..].IndexOfAny('，', ',') >= 0)) return NewsSource.Media;
        return before[cue..].ContainsAny(EventWords.ContrastClauses) ? NewsSource.Media : source;
    }
}
