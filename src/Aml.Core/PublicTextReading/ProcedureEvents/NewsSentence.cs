using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class NewsSentence(NewsText news, int start, int length)
{
    public const int CueWindow = 200, MaxQuote = 200;

    private WrittenText? _text;
    private EventSlots? _slots;
    private List<(string Word, string? Category)>? _offences;
    private List<NewsClause>? _clauses, _amountClauses;

    public NewsText News => news;
    public int Start => start;
    public int TextStart => start + length - Text.Written.TrimStart().Length;
    public string Quote => Text.Written.Trim() is var whole && whole.Length > MaxQuote ? TextCharacters.Head(whole, MaxQuote) + "…" : whole;
    public EventSlots Slots => _slots ??= news.SlotsOf(Text);
    public EventSlots SlotsUntil(NewsClause clause) => news.SlotsOf(Text.Part(0, clause.End - start));
    public List<(string Word, string? Category)> Offences => _offences ??= OffenceWords.Read(EventSlots.Head(Text));

    public WrittenText Text => _text ??= news.Text.Part(start, length);

    public List<NewsClause> Clauses => _clauses ??= [.. ReadClauses()];
    public List<NewsClause> AmountClauses => _amountClauses ??=
        Clauses.FindAll(c => c.End <= start + EventSlots.MaxText && c.Triggers.Count == 0 && c.Amount is not null);

    private IEnumerable<NewsClause> ReadClauses()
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
        if (source == NewsSource.Defence && Authority().IsMatch(before[..cue])) return NewsSource.Media;
        return before[cue..].ContainsAny(EventWords.ContrastClauses) ? NewsSource.Media : source;
    }

    [GeneratedRegex($@"(?:^|[，,；;])\s*{EventWords.PlaceWords}{{0,2}}(?:(?:地方|高等|最高)?法院|高院|地院|法官|合議庭|警方|檢方|檢警|檢調|檢察官|地檢署|調查局|監所|看守所)(?:發言人|人員|官員|方面)?(?:對外|出面|隨後|[也則已均]|[今昨][天日])?$")]
    private static partial Regex Authority();
}
