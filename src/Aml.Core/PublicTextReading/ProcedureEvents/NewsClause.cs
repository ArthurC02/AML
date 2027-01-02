using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class NewsClause(NewsSentence sentence, int start, string blanked)
{
    private EventSlots? _slots;
    private List<EventTrigger>? _triggers;
    private RequestedSteps? _requests;
    private int? _modalEnd;

    public NewsSentence Sentence => sentence;
    public string Read => blanked;
    public int Start => start;
    public int End => start + blanked.Length;
    public required bool UnderCondition { get; init; }
    public EventSlots Slots => _slots ??= sentence.News.SlotsOf(Text);
    public string? Amount => EventSlots.Amount(Text);
    public List<EventTrigger> Triggers => _triggers ??= EventTriggers.Placed(blanked);
    public RequestedSteps Requests => _requests ??= new(blanked, Triggers);
    public bool TellsBail => Triggers.Exists(t => t.Type == NewsEventType.Bail);
    public bool PaysBail => blanked.AsSpan().ContainsAny(EventWords.BailMoney);
    public bool MayPayBail => PaysBail || BareAmount().IsMatch(blanked);
    public bool SpeaksOfAnotherPerson => AnotherPerson().IsMatch(blanked);

    public EventSlots Dated(EventTrigger trigger)
    {
        var opensWithRuling = trigger.Type is NewsEventType.Conviction or NewsEventType.Acquittal && blanked.AsSpan(0, trigger.At).IsWhiteSpace();
        return opensWithRuling && Slots.Date is null && sentence.Clauses.Find(c => c.End + 1 == start) is { TellsPronouncement: true } before ? before.Slots : Slots;
    }

    private bool TellsPronouncement => Slots.Date is { } date && blanked.TrimEnd().EndsWith(date + StageGlossary.Pronounced, StringComparison.Ordinal);

    private WrittenText Text => sentence.News.Text.Part(start, blanked.Length);
    private int ModalEnd => _modalEnd ??= SentenceText.FirstModalEnd(blanked);

    public NewsCertainty Certainty(EventTrigger trigger)
    {
        var (from, to) = (Math.Max(0, trigger.At - NewsSentence.CueWindow), Math.Min(blanked.Length, trigger.End + NewsSentence.CueWindow));
        var before = blanked.AsSpan(from, trigger.At - from);
        var after = blanked.AsSpan(trigger.End, to - trigger.End);
        var requested = !trigger.Word.StartsWith(EventWords.SummaryJudgmentRequest, StringComparison.Ordinal)
            && (trigger.Word == EventWords.DetentionRequest || before.Contains(EventWords.Request, StringComparison.Ordinal) || after.Contains(EventWords.Request, StringComparison.Ordinal))
            && Requests.Asks(trigger, from, to);
        if (requested && blanked.AsSpan(from, to - from) is var around && around.ContainsAny(EventWords.Refusals) && Refusal().IsMatch(around)) return NewsCertainty.Negated;
        if (InQuestion(before) || NotYetDone().IsMatch(before) || SaidToBeUntrue().IsMatch(after)) return NewsCertainty.Hedged;
        if (SentenceText.EndsWithAny(SentenceText.WithoutPassive(before), EventWords.Denials) || SentenceText.Negated(blanked, trigger.At)) return NewsCertainty.Negated;
        if (ModalEnd <= trigger.At || UnderCondition) return NewsCertainty.Hedged;
        if (trigger.Type == NewsEventType.Conviction && SentenceProposed().Match(before.ToString()) is { Success: true } proposed) return proposed.Groups["refused"].Success ? NewsCertainty.Negated : NewsCertainty.Requested;
        return requested && !after.ContainsAny(EventWords.Granted) ? NewsCertainty.Requested : NewsCertainty.Stated;
    }

    private static bool InQuestion(ReadOnlySpan<char> before) =>
        SentenceText.WithoutPassive(before).EndsWith(EventWords.Whether, StringComparison.Ordinal)
        || before.Contains(EventWords.NotNecessarily, StringComparison.Ordinal) || before.Contains(EventWords.NotRuledOut, StringComparison.Ordinal);

    [GeneratedRegex("(?:否認|駁斥)(?:遭到?|被|已經?|曾經?)*$|(?:警方|檢方|檢警|法院|地院|高院|地檢署|監所|官方)[^，,]{0,4}(?:否認|駁斥)[^，,]{1,8}(?:已經?|曾經?)(?:遭到?|被)?$|將(?:[於由]|在(?![場逃押]))[^，,遭被獲經]{1,12}$")]
    private static partial Regex NotYetDone();

    [GeneratedRegex("^[^，,]{0,4}(?:傳聞|謠言|謠傳|傳言|說法|消息|報導)[^，,]{0,6}(?:不實|有誤|錯誤|非事實|非屬實|為假|子虛)")]
    private static partial Regex SaidToBeUntrue();

    private const string DeniedOrAsked = $"(?:{SentenceWords.NegationWords})(?:(?:{SentenceWords.PassiveWords})(?:{EventWords.CourtWords})?)?";

    [GeneratedRegex($"(?<!{DeniedOrAsked}|(?:{EventWords.HopeWords})(?:{EventWords.CourtWords}))(?:{EventWords.RefusalWords})(?<!反駁回(?=應)|不准(?=確(?!認)))")]
    private static partial Regex Refusal();

    private const string Prosecution = "(?:檢察官|檢方|公訴人)?";
    private const string Manner = "(?:依法|從重|應)?";
    private const string NotAdopted = $"(?:{SentenceWords.NegationWords}|不|非|拒絕?)(?:予|能|願|完全|全然|全)?";
    internal const string ProposalWords = $"(?<!(?<!{NotAdopted})(?:依[據照]?|按照?|(?<![依按])照|[採采][納用]?|接受|參酌|參考|同意|符合){Prosecution}[的之]?)(?:建議|請求|要求|主張|訴請)";

    [GeneratedRegex($"(?:(?<refused>(?<!{DeniedOrAsked}|(?:{EventWords.HopeWords}|{EventWords.Request}|要求|主張)(?:{EventWords.CourtWords})?)(?:駁回{Prosecution}(?:建議|請求|要求|主張)?|撤銷(?:原審?|[一二]審)?))|{ProposalWords})(?:{EventWords.CourtWords})?{Manner}(?:[對將][^，,]{{1,24}})?{Manner}$")]
    private static partial Regex SentenceProposed();

    internal const string SomePeopleWords = "[0-9一兩二三四五六七八九十](?:人(?!民)|名)";
    internal const string AnotherPersonWords = "[甲乙丙丁戊](?!基)|被害人|某人|乘客|民眾|路人|(?<!姓|[該這]名?)[男女]子";

    [GeneratedRegex(SomePeopleWords + "|" + AnotherPersonWords)]
    private static partial Regex AnotherPerson();

    [GeneratedRegex(@"^\s*(?:金額[^\d一兩二三四五六七八九十百]{0,4})?(?:新[臺台]幣|[臺台]幣)?[\d,.一兩二三四五六七八九十百千萬億]+元\s*$")]
    private static partial Regex BareAmount();
}
