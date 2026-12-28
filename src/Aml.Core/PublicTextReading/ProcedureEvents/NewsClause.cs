using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class NewsClause(NewsSentence sentence, int start, string blanked)
{
    private EventSlots? _slots;
    private int? _modalEnd;
    private bool? _hasPronoun;

    public NewsSentence Sentence => sentence;
    public int Start => start;
    public int End => start + blanked.Length;
    public required bool UnderCondition { get; init; }
    public bool HasPronoun => _hasPronoun ??= Pronoun().IsMatch(blanked);
    public EventSlots Slots => _slots ??= sentence.News.SlotsOf(sentence.News.Text.Substring(start, blanked.Length));

    private int ModalEnd => _modalEnd ??= SentenceText.FirstModalEnd(blanked);

    public List<EventTrigger> Triggers() => EventTriggers.Placed(blanked);

    public NewsCertainty Certainty(EventTrigger trigger)
    {
        var (from, to) = (Math.Max(0, trigger.At - NewsSentence.CueWindow), Math.Min(blanked.Length, trigger.End + NewsSentence.CueWindow));
        var before = blanked.AsSpan(from, trigger.At - from);
        var after = blanked.AsSpan(trigger.End, to - trigger.End);
        var requested = !trigger.Word.StartsWith(EventWords.SummaryJudgmentRequest, StringComparison.Ordinal)
            && (trigger.Word == EventWords.DetentionRequest || before.Contains(EventWords.Request, StringComparison.Ordinal) || after.Contains(EventWords.Request, StringComparison.Ordinal));
        if (requested && blanked.AsSpan(from, to - from).ContainsAny(EventWords.Refused)) return NewsCertainty.Negated;
        if (InQuestion(before)) return NewsCertainty.Hedged;
        if (SentenceText.EndsWithAny(SentenceText.WithoutPassive(before), EventWords.Denials) || SentenceText.Negated(blanked, trigger.At)) return NewsCertainty.Negated;
        if (ModalEnd <= trigger.At || UnderCondition) return NewsCertainty.Hedged;
        return requested && !after.ContainsAny(EventWords.Granted) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private static bool InQuestion(ReadOnlySpan<char> before) =>
        SentenceText.WithoutPassive(before).EndsWith(EventWords.Whether, StringComparison.Ordinal)
        || before.Contains(EventWords.NotNecessarily, StringComparison.Ordinal) || before.Contains(EventWords.NotRuledOut, StringComparison.Ordinal);

    [GeneratedRegex("(?<!其)他(?![們人])|她(?!們)|該男|該女|渠(?!道)|(?<![尤極])其(?![他中餘實後次])")]
    private static partial Regex Pronoun();
}
