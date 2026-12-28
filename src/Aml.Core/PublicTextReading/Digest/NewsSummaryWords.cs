using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.PublicTextReading.Digest;

internal static class NewsSummaryWords
{
    public static string Reported(NewsItem news, string cite) =>
        $"{news.Publisher}{(news.PublishedOn is { } d ? $"（{d}）" : "")}報導「{news.Title}」{cite}。";

    public static string People(IEnumerable<string> people) => $"報導人物：{string.Join("、", people)}。";

    public const string NoEvents = "報導中未讀到偵查、起訴、判決等事件。";

    public static string ActorEvents(string? actor, IEnumerable<string> phrases, string cite) => $"{actor ?? "未指明對象"}：{string.Join("；", phrases)}{cite}。";

    public const string ProfileName = "名單人物";
    public const string ProfileSurname = "與名單人物同姓的匿稱";

    public static string Person(string name, List<string> notes) => notes.Count > 0 ? $"{name}（{string.Join("；", notes)}）" : name;

    private static string Verb(NewsCertainty certainty, NewsEventType type) => certainty switch
    {
        NewsCertainty.Negated => "未" + Label(type),
        NewsCertainty.Hedged => Label(type) + "（報導為推測、條件或疑問）",
        NewsCertainty.Requested => "聲請" + Label(type) + "（尚未裁定）",
        _ => Label(type),
    };

    public static string Offences(IEnumerable<string> offences) => string.Join("、", offences);

    public static string RequestedPenalty(string asked) => "求刑" + asked;

    public const string Final = "判決確定";

    public static string Phrase(NewsEvent e, List<string> extra) =>
        $"{((e.DateValue?.ToString() ?? e.Date) is { } date ? date + " " : "")}{e.Agency}{Verb(e.Certainty, e.Type)}{(extra.Count > 0 ? $"（{string.Join("；", extra)}）" : "")}";

    public static string? Source(NewsSource source) => source switch
    {
        NewsSource.Investigators => "檢警調說法",
        NewsSource.Court => "法院認定",
        NewsSource.Defence => "被告方說法",
        NewsSource.UnnamedSource => "不具名消息",
        _ => null,
    };

    private static string Label(NewsEventType type) => Labels.GetValueOrDefault(type) ?? Code(type);

    private static readonly Dictionary<NewsEventType, string> Labels = new()
    {
        [NewsEventType.Investigation] = "偵辦或調查",
        [NewsEventType.Search] = "搜索",
        [NewsEventType.Questioning] = "約談",
        [NewsEventType.Arrest] = "逮捕或拘提",
        [NewsEventType.Referral] = "移送",
        [NewsEventType.Detention] = "羈押",
        [NewsEventType.Bail] = "交保或釋放",
        [NewsEventType.AssetRestraint] = "扣押或凍結",
        [NewsEventType.Indictment] = "起訴",
        [NewsEventType.NonIndictment] = "不起訴",
        [NewsEventType.Conviction] = "判決有罪",
        [NewsEventType.Acquittal] = "判決無罪",
        [NewsEventType.Appeal] = "上訴或更審",
        [NewsEventType.Confiscation] = "沒收或追徵",
        [NewsEventType.Fine] = "罰金",
        [NewsEventType.RegulatoryPenalty] = "行政裁罰",
        [NewsEventType.WantedNotice] = "通緝",
        [NewsEventType.Extradition] = "遣返或引渡",
        [NewsEventType.PriorRecord] = "前案紀錄",
    };
}
