using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

public sealed partial class NewsText(WrittenText text, PartialDate? publishedOn = null, DateOnly? asOf = null)
{
    private static readonly char[] Marks = [.. SentenceText.SentenceEnds, .. SentenceText.ClauseEnds, '、'];

    private string? _blanked;

    public WrittenText Text => text;
    public PartialDate? PublishedOn => publishedOn;
    internal int? LatestYear => publishedOn?.Year ?? asOf?.Year;
    internal string Blanked => _blanked ??= TextSpacing.Blank(EachStepInItsClause(TextSpacing.Blank(Aside().Replace(Text.Read, m => m.Value.Replace('，', '、')), EventTriggers.BailAsPretext())), SentencePatterns.Quoted());

    [GeneratedRegex("（[^（）。；\n]{0,30}）")]
    private static partial Regex Aside();

    internal NewsText ReadAs(WrittenText withNames) => new(withNames, publishedOn, asOf);

    internal EventSlots SlotsOf(WrittenText part) => EventSlots.Of(part, publishedOn, LatestYear);

    internal IEnumerable<NewsSentence> Sentences() =>
        SentenceText.Spans(Blanked, SentenceText.SentenceEnds).Where(s => s.Length > 0).Select(s => new NewsSentence(this, s.Start, s.Length));

    private static string EachStepInItsClause(string text)
    {
        var (read, from) = (text.ToCharArray(), 0);
        foreach (var (start, _) in SentenceText.Spans(text, Marks).Where(s => s.Start > 0 && (text[s.Start - 1] != '、' || TellsOutcome(text.Substring(s.Start, s.Length)))))
        {
            read[start - 1] = text[start - 1] == '、' && EventTriggers.Placed(text[from..(start - 1)]).Count > 0 ? '，' : text[start - 1];
            from = start;
        }
        return new string(read);
    }

    private static bool TellsOutcome(string words) => words.AsSpan().ContainsAny(EventWords.Outcomes) || EventTriggers.Placed(words).Count > 0;
}
