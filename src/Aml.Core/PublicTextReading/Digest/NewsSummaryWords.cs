using System.Globalization;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.PublicTextReading.Digest;

internal static class NewsSummaryWords
{
    public static string Reported(NewsItem news, string cite) =>
        $"{news.Publisher}{(news.PublishedOn is { } d ? $"（{d}）" : "")}報導「{news.Title}」{cite}。";

    public static string People(IEnumerable<string> people) => $"報導人物：{Join(people)}。";

    public const string NoEvents = "報導中未讀到偵查、起訴、判決等事件。";

    public static string NotRead(UnreadNews unread) => unread == UnreadNews.Pending ? "尚未判讀（公開資料平台無法使用，待恢復後補讀）" : "未判讀（公開資料平台在等待時限內無法使用，不再自動補讀）";

    public static string NoEventsKnown(UnreadNews unread) => NotRead(unread) + "，不代表報導中沒有偵查、起訴、判決等事件。";

    public const string NotNamed = "本句未指明對象";
    public const string Unresolved = "對象待核，請看原文";

    public static string ActorEvents(string actor, IEnumerable<string> phrases, string cite) => $"{actor}：{string.Join("；", phrases)}{cite}。";

    public static string Quoted(string phrase, string quote) => $"{phrase}「{quote}」";

    public const string ProfileName = "名單人物";
    public const string ProfileSurname = "與名單人物同姓的匿稱";

    public static string Person(string name, List<string> notes) => notes.Count > 0 ? $"{name}（{string.Join("；", notes)}）" : name;

    public static string PersonOfTheList(string? name) => ProfileName + name;

    public static string NothingOfPerson(string person, string cite) => $"報導中未讀到{person}本人的偵查、起訴、判決等事件{cite}。";

    public static string PersonAbsent(string cite) => $"報導中未讀到名單人物姓名{cite}。";

    public static string PersonUnsettled(string person, string cite) => $"報導提到{person}，但所載事件的對象待核，未認定為其本人{cite}。";

    public static string MoreAfter(int events) => string.Create(CultureInfo.InvariantCulture, $"；另有 {events} 項見引用來源的原句");

    public static string ToCheck(IReadOnlyList<ReviewPassage?> passages, string told, string cite) => ActorEvents(Unresolved + PlacesOf(passages), [told], cite);

    private static string PlacesOf(IReadOnlyList<ReviewPassage?> passages)
    {
        var places = passages.Where(p => p?.Start is not null).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p!.Start + 1}–{p.End}")).ToList();
        if (places.Count > 0) return $"第 {string.Join("、", places)} 字";
        return passages.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"，共 {passages.Count} 處") : "";
    }

    public const string OwnerToCheck = "（對象待核）";

    public static string MoreUnresolved(int events) => string.Create(CultureInfo.InvariantCulture, $"另有 {events} 項事件對象待核，見本則新聞的事件清單");

    public static string LeadOf(string quote, string cite) => $"報導原句：「{quote}」{cite}。";

    public static string GainsOf(IEnumerable<string> gains) => $"報導所載涉案金額（未認定屬於誰）：{Join(gains)}";

    public static string Other(string name) => name + "（其他人）";

    public static string SameSurname(string name) => name + "（與名單人物同姓的匿稱，是否同一人待核）";

    public const string NoPart = "未讀到本人的案件事件";
    public const string PartUnsettled = "報導載有案件事件，但對象待核，未認定為其本人";

    public static string Titled(string title) => title.Length > 0 ? $"報導標題「{title}」。" : "";

    public const string MayBeAppealed = "報導載明可上訴";

    public static string ByModel(string told) => $"新聞模型補充（規則未讀出，僅供參考）：{told}。";

    public static string MayBe(string owner) => $"新聞模型認為可能是{owner}";

    public static string CheckTheOrder(string told) => $"請核對先後順序與原文（新聞模型讀出同一程序的不同狀態，僅供參考）：{told}";

    public static string CheckTheRefusal(string actor, IEnumerable<string> told, string cite) => $"請優先核對原文（同一程序另載駁回或不准，是否已執行未載明）：{ActorEvents(actor, told, cite)}";

    public static string Part(string person, IEnumerable<string> told) => JoinParts(told) is { Length: > 0 } said ? $"{person}：{said}" : person;

    public static string AlsoNamed(IEnumerable<string> names) => $"報導另提到（未讀出其與案件的關係）：{Join(names)}";

    public static string Employers(IEnumerable<string> names) => $"報導所載任職機構：{Join(names)}";

    public static string FirmsByModel(IEnumerable<string> names) => $"報導提到的公司或機構（新聞模型讀出，僅供參考）：{Join(names)}";

    public const string NoFirms = "涉案公司或機構：未讀出，請看原文";
    public const string NoPeople = "涉案人物：未讀出，請看原文";

    public static string PointedAtByModel(string question, IEnumerable<string> quotes) =>
        $"語言模型指出可能寫到{question}的報導原句（請自行判讀，未認定是誰的行為）：{InQuotes(quotes)}";

    public static string OffencesOf(string person, IEnumerable<string> offences, IEnumerable<string> categories) =>
        $"{person}：{Join(offences)}{(Join(categories) is { Length: > 0 } kinds ? InBrackets("風險類別：" + kinds) : "")}";

    public static string SharedSentence(string person, IEnumerable<string> offences) => $"{person}：同句所載 {Join(offences)}；該句另載其他人或對象待核的事件，罪名歸屬依下列原句認定";

    public const string NoOffences = "罪名：未讀出，請看原文";

    public static string Deeds(IEnumerable<string> quotes) => $"報導原句：{InQuotes(quotes)}";

    private static string InQuotes(IEnumerable<string> quotes) => string.Concat(quotes.Select(q => $"「{q}」"));

    public static string NoDeeds(string title) => $"行為手法：未讀出，請看原文{(title.Length > 0 ? $"（報導標題「{title}」）" : "")}";

    public static string Agencies(IEnumerable<string> agencies) => $"報導所載承辦或裁判機關：{Join(agencies)}（機關所在，不是當事人地址）";

    public const string NoAgencies = "承辦或裁判機關：未讀出，請看原文";
    public const string NoPlace = "行為發生地：未讀出，請看原文";

    public static string Dated(string date, string? written) => written is null || written == date ? date : $"{date}（原文「{written}」）";

    public static string Undated(string? written) => $"「{written}」（無法換算日期）";

    public const string NoEventDates = "事件日期：未讀出，請看原文";
    public const string PersonUndated = "名單人物的事件日期：未讀出，請看原文";
    public const string ProcedureDates = "以上是偵查、起訴、判決等程序的日期；行為發生日期未讀出";

    public static string Names(string person, int mentions) => string.Create(CultureInfo.InvariantCulture, $"原文載有名單人物姓名「{person}」（出現 {mentions} 次）");

    public static string SurnameOnly(IEnumerable<string> forms) => $"原文未載名單人物全名，只有同姓匿稱「{Join(forms)}」，是否為同一人待核。";

    public const string NamesNobody = "原文未讀到名單人物姓名，與對象是否相關請看原文。";
    public const string TellsOfPerson = "，並載有此人的案件事件。";
    public const string TellsOfNobodySettled = "；所載案件事件的對象待核。";
    public const string TellsOfOthers = "；所載案件事件的當事人是其他人或未指明，未認定為名單人物。";
    public const string TellsNoEvent = "；未讀到偵查、起訴、判決等事件。";

    private static string Step(NewsEvent told) => told.StatesTold is { Count: > 0 } states
        ? string.Join("、", states.Select(state => InState(state, told))) : Verb(told.Certainty, told.Type);

    private static string InState(ProcedureState state, NewsEvent told) => state switch
    {
        ProcedureState.Requested => Verb(NewsCertainty.Requested, told.Type),
        ProcedureState.Granted => Labels[told.Type] + "（報導載明准許，非執行）",
        ProcedureState.Refused => Verb(NewsCertainty.Negated, told.Type) + "（報導載明駁回或不准）",
        ProcedureState.Executed => Labels[told.Type] + "（報導載明已執行）",
        ProcedureState.Negated => Verb(NewsCertainty.Negated, told.Type),
        ProcedureState.Uncertain => Verb(NewsCertainty.Hedged, told.Type),
        _ => Verb(told.Certainty, told.Type),
    };

    private static string Verb(NewsCertainty certainty, NewsEventType type) => certainty switch
    {
        NewsCertainty.Negated => "未" + Labels[type],
        NewsCertainty.Hedged => Labels[type] + "（報導為推測、條件或疑問）",
        NewsCertainty.Requested => "聲請" + Labels[type] + "（僅聲請，非裁定）",
        _ => Labels[type] + ExecutionToCheck(type, certainty),
    };

    public static string ExecutionToCheck(NewsEventType type, NewsCertainty certainty) =>
        (type, certainty) is (NewsEventType.Arrest or NewsEventType.Detention, NewsCertainty.Stated) ? "（是否已執行，請核對原文）" : "";

    public static string RequestedPenalty(string asked) => "求刑" + asked;

    public const string Final = "判決確定";
    public const string Overturned = "報導載明其後改判無罪";
    public const string Vacated = "報導載明其後原裁定遭撤銷，請核對是否另有裁定";

    public static string Phrase(NewsEvent e, List<string> extra) =>
        $"{((e.DateValue?.ToString() ?? e.Date) is { } date ? date + " " : "")}{e.Agency}{Step(e)}{(extra.Count > 0 ? $"（{string.Join("；", extra)}）" : "")}";

    public static string? Source(NewsSource source) => source switch
    {
        NewsSource.Investigators => "檢警調說法",
        NewsSource.Court => "法院認定",
        NewsSource.Defence => "被告方說法",
        NewsSource.UnnamedSource => "不具名消息",
        _ => null,
    };

    public static string ToldAs(string word) => $"報導用語：{word}";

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
