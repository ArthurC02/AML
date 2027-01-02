using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal readonly record struct EventTrigger(NewsEventType Type, Match Match)
{
    public int At => Match.Index;
    public int End => Match.Index + Match.Length;
    public string Word => Match.Value;
    public bool OfCustody => Type is NewsEventType.Arrest or NewsEventType.Detention;
}

internal static partial class EventTriggers
{
    internal const int MaxTriggers = 1000;

    public static List<EventTrigger> Placed(string clause)
    {
        var found = Triggers.SelectMany(t => t.Pattern.Matches(clause).Take(MaxTriggers).Select(m => new EventTrigger(t.Type, m))).OrderBy(t => t.At);
        var placed = new List<EventTrigger>();
        foreach (var trigger in found.Where(t => placed.Count == 0 || t.At >= placed[^1].End)) placed.Add(trigger);
        placed.RemoveAll(t => t.Type == NewsEventType.Indictment && t.End < clause.Length && clause[t.End] == EventWords.DocumentMark);
        return placed;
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

    [GeneratedRegex("約談(?<![合簽毀新換續解租條契商和締履]約談(?=判(?![決刑處讀斷])))|傳喚(?<!宣傳喚(?=[起醒]))|訊問(?<!簡訊問|[資通短視]訊問(?=[卷題世診候]))|複訊(?!息|號(?!稱))|到案說明|通知到案")]
    private static partial Regex QuestioningPattern();

    [GeneratedRegex("逮捕|批捕|刑事拘留|刑拘|逕行拘提|拘提|拘捕|緝獲|緝捕|落網(?<![部跌墜掉]落網(?=[路站頁址]))")]
    private static partial Regex ArrestPattern();

    [GeneratedRegex("移送|函送|送辦")]
    private static partial Regex ReferralPattern();

    internal const string BailWords = "交保(?!金(?!額))(?<![提繳送轉]交保(?=證(?!金)|[險護管]))|具保(?<![工家文玩道出]具保(?=證(?!金)|[險養固護管]))|取保候審|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押(?!裁定)|獲釋|釋放|假釋|無保請回";

    internal static List<string> WordsOfRelease(string read) => [.. BailPattern().Matches(read).Select(m => m.Value).Distinct(StringComparer.Ordinal)];

    internal static bool IsPlainBail(string word) => word.Contains('保') && word != "無保請回";

    [GeneratedRegex(BailWords)]
    private static partial Regex BailPattern();

    private const string Favour = "(?:(?:判處?|獲)?緩刑|減刑|輕判|從輕(?:量刑|判決|發落)|保外就醫|不起訴|無罪|撤案|脫罪)", Joined = "(?:、|和|及|與|或|以及)";
    private const string ArrangedBail = $@"(?<![已業經])(?:代|幫|替|為|協助)[^，,。；;、\n]{{0,10}}?辦理?(?:{Favour}{Joined}){{0,4}}(?:{BailWords})(?:{Joined}(?:{Favour}|{BailWords})){{0,4}}";

    [GeneratedRegex($"{ArrangedBail}等?(?:相關)?(?:手續|事宜|服務|業務)?(?:為由|為名|之名|的?名義|為(?:藉口|借口|幌子|誘?餌))|[謊佯誆騙假訛]稱[^，,。；;、\n]{{0,10}}?{ArrangedBail}")]
    internal static partial Regex BailAsPretext();

    [GeneratedRegex("羈押(?!(?:審查)?庭)|收押|聲押|延押")]
    private static partial Regex DetentionPattern();

    [GeneratedRegex("扣押(?<!(?:偽造|變造|假的)(?!文書|公文|私文)(?:[^，,。；經由被遭後案並而及]{0,8}[院署官])?的?假?扣押(?=(?:執行)?(?:命令|令|裁定|公文)))|查扣|凍結|查封|禁止處分|警示帳戶|圈存")]
    private static partial Regex AssetRestraintPattern();

    [GeneratedRegex("提起公訴|聲請簡易判決處刑")]
    private static partial Regex IndictmentPattern();

    [GeneratedRegex("獲判無罪|判無罪|無罪確定|無罪定讞|(?<!(?:[請求應未不得當盼望待籲爭]|主張)[^，,。；]{0,12})(?:諭知|宣告)[^，,。、]{0,14}?無罪(?!判決|部|之|與|或)")]
    private static partial Regex AcquittalPattern();

    [GeneratedRegex("非常上訴|(?<!可|(?<!不)得|可提起|(?<!不)得提起)(?:提起)?上訴(?<![線路晚網]上訴(?=[說苦求]))|(?<!可|(?<!不)得)抗告|聲請再審|發回[^，,。；;]{0,6}更(?:[審裁]|為裁定)|(?:撤銷|廢棄)(?:原|羈押|交保)裁定|原裁定[^，,。；;]{0,4}(?:撤銷|廢棄)|(?<!變)更[一二三四五]審")]
    private static partial Regex AppealPattern();

    [GeneratedRegex("沒收(?!到(?!案|(?:期|庭|場|手)[的之被]))|追徵|追繳")]
    private static partial Regex ConfiscationPattern();

    [GeneratedRegex("(?<!易科)罰金|罰款")]
    private static partial Regex FinePattern();

    [GeneratedRegex("罰鍰|裁罰|核處|糾正|違約金|過怠金|停止買賣|停業|解除[^，,]{0,6}職務|撤銷[^，,]{0,4}許可")]
    private static partial Regex RegulatoryPattern();

    [GeneratedRegex("通緝")]
    private static partial Regex WantedPattern();

    [GeneratedRegex("引渡|遣返|遣送|押解回[臺台]|解送回[臺台]")]
    private static partial Regex ExtraditionPattern();
}
