using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

public sealed partial class NewsText(WrittenText text, PartialDate? publishedOn = null, DateOnly? asOf = null)
{
    private static readonly char[] Marks = [.. SentenceText.SentenceEnds, .. SentenceText.ClauseEnds, '、'];

    private const int FrameWindow = 600;

    private string? _blanked;

    public WrittenText Text => text;
    public PartialDate? PublishedOn => publishedOn;
    internal int? LatestYear => publishedOn?.Year ?? asOf?.Year;
    internal string Blanked => _blanked ??= EachDefendantInTheirSentence(TextSpacing.Blank(EachStepInItsClause(TextSpacing.Blank(Aside().Replace(Text.Read, m => m.Value.Replace('，', '、')), EventTriggers.BailAsPretext())), SentencePatterns.Quoted()));

    [GeneratedRegex("（[^（）。；\n]{0,30}）")]
    private static partial Regex Aside();

    internal NewsText ReadAs(WrittenText withNames) => new(withNames, publishedOn, asOf);

    internal EventSlots SlotsOf(WrittenText part) => EventSlots.Of(part, publishedOn, LatestYear);

    internal IEnumerable<NewsSentence> Sentences() =>
        SentenceText.Spans(Blanked, SentenceText.SentenceEnds).Where(s => s.Length > 0).Select(s => new NewsSentence(this, s.Start, s.Length));

    private static string EachDefendantInTheirSentence(string text) =>
        NextDefendant().Replace(text, m => Surnames.IsCommonSurname(m.Groups["name"].ValueSpan[0]) && !IsFramed(text, m.Index) ? "；" : m.Value);

    private static bool IsFramed(string text, int at)
    {
        var before = text[Math.Max(0, at - FrameWindow)..at];
        var start = before.LastIndexOfAny(SentenceText.SentenceEnds) + 1;
        return (start == 0 && at > FrameWindow) || Framing().IsMatch(before, start);
    }

    [GeneratedRegex(@"[，,](?=被告人?(?<name>\p{IsCJKUnifiedIdeographs}{2,4}?)(?:犯[^，,。；]{1,30}罪[，,]|(?:獲判|被判|判決)無罪))(?<=[判處](?:[^，,。；！？\n]{0,20}(?:年|月|日|死刑|無期徒刑|緩刑)|無罪)[^。；！？\n]{0,60}[，,])")]
    private static partial Regex NextDefendant();

    [GeneratedRegex($"若|如果|假如|一旦|求[刑處]|建請|聲請|{EventWords.HopeWords}|{NewsClause.ProposalWords}|{EventWords.OtherCaseWords}")]
    private static partial Regex Framing();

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
