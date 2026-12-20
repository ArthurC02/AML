using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>The keywords that name a news event, and the places they take in a clause.</summary>
internal static partial class EventTriggers
{
    internal const int MaxTriggers = 1000;

    /// <summary>One event a place: 不起訴 is not also 起訴, and the 起訴 of 起訴書 is none.</summary>
    public static List<(NewsEventType Type, Match Match)> Placed(string clause)
    {
        var found = Triggers.SelectMany(t => t.Pattern.Matches(clause).Take(MaxTriggers).Select(m => (t.Type, m))).OrderBy(x => x.m.Index);
        var placed = new List<(NewsEventType Type, Match Match)>();
        var end = 0;
        foreach (var trigger in found) end = Place(clause, trigger, end, placed);
        return placed;
    }

    // The end of the place the trigger takes, or the place before it when the trigger falls inside that one.
    private static int Place(string clause, (NewsEventType Type, Match Match) trigger, int end, List<(NewsEventType Type, Match Match)> placed)
    {
        var (type, m) = trigger;
        if (m.Index < end) return end;
        var after = m.Index + m.Length;
        if (!(type == NewsEventType.Indictment && after < clause.Length && clause[after] == EventWords.DocumentMark)) placed.Add(trigger);
        return after;
    }

    private static readonly (NewsEventType Type, Regex Pattern)[] Triggers =
    [
        (NewsEventType.Investigation, InvestigationPattern()), (NewsEventType.Search, SearchPattern()), (NewsEventType.Questioning, QuestioningPattern()),
        (NewsEventType.Arrest, ArrestPattern()), (NewsEventType.Referral, ReferralPattern()), (NewsEventType.Bail, BailPattern()),
        (NewsEventType.Detention, DetentionPattern()), (NewsEventType.AssetRestraint, AssetRestraintPattern()),
        (NewsEventType.NonIndictment, StagePatterns.Dismissal()), (NewsEventType.Indictment, IndictmentPattern()),
        (NewsEventType.Indictment, StagePatterns.Indictment()), (NewsEventType.Acquittal, AcquittalPattern()),
        (NewsEventType.Conviction, StagePatterns.Conviction()), (NewsEventType.Conviction, StagePatterns.Final()),
        (NewsEventType.Acquittal, StagePatterns.Acquittal()),
        (NewsEventType.Appeal, AppealPattern()), (NewsEventType.Confiscation, ConfiscationPattern()), (NewsEventType.Fine, FinePattern()),
        (NewsEventType.RegulatoryPenalty, RegulatoryPattern()), (NewsEventType.WantedNotice, WantedPattern()), (NewsEventType.Extradition, ExtraditionPattern()),
    ];

    internal const string InquiryWords = "偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])";
    internal const string InvestigationWords = InquiryWords + "|立案";

    [GeneratedRegex(InvestigationWords)]
    internal static partial Regex InvestigationPattern();

    [GeneratedRegex("搜索|搜查")]
    private static partial Regex SearchPattern();

    [GeneratedRegex("約談|傳喚|訊問|複訊|到案說明|通知到案")]
    private static partial Regex QuestioningPattern();

    [GeneratedRegex("逮捕|逕行拘提|拘提|拘捕|緝獲|緝捕|落網")]
    private static partial Regex ArrestPattern();

    [GeneratedRegex("移送|函送|送辦")]
    private static partial Regex ReferralPattern();

    // Listed before detention: 停止羈押 and 撤銷羈押 end a detention.
    internal const string BailWords = "交保|具保|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押|獲釋|釋放|假釋|無保請回";

    [GeneratedRegex(BailWords)]
    private static partial Regex BailPattern();

    [GeneratedRegex("羈押|收押|聲押|延押")]
    private static partial Regex DetentionPattern();

    [GeneratedRegex("扣押|查扣|凍結|查封|禁止處分|警示帳戶|圈存")]
    private static partial Regex AssetRestraintPattern();

    [GeneratedRegex("提起公訴|聲請簡易判決處刑")]
    private static partial Regex IndictmentPattern();

    [GeneratedRegex("獲判無罪|判無罪|無罪確定|無罪定讞")]
    private static partial Regex AcquittalPattern();

    // 可上訴 and 得上訴 say a ruling can still be appealed, not that anyone appealed; 不得上訴 stays, as a negated appeal.
    [GeneratedRegex("非常上訴|(?<!可|(?<!不)得|可提起|(?<!不)得提起)(?:提起)?上訴|(?<!可|(?<!不)得)抗告|聲請再審|發回更審|更[一二三四五]審")]
    private static partial Regex AppealPattern();

    [GeneratedRegex("沒收|追徵|追繳")]
    private static partial Regex ConfiscationPattern();

    // 罰金 is the criminal court's; 易科罰金 converts a prison term and is no fine of its own.
    [GeneratedRegex("(?<!易科)罰金|罰款")]
    private static partial Regex FinePattern();

    // 罰鍰 and the like are a regulator's or an exchange's, not a court's.
    [GeneratedRegex("罰鍰|裁罰|核處|糾正|違約金|過怠金|停止買賣|停業|解除[^，,]{0,6}職務|撤銷[^，,]{0,4}許可")]
    private static partial Regex RegulatoryPattern();

    [GeneratedRegex("通緝")]
    private static partial Regex WantedPattern();

    [GeneratedRegex("引渡|遣返|遣送|押解回[臺台]|解送回[臺台]")]
    private static partial Regex ExtraditionPattern();
}
