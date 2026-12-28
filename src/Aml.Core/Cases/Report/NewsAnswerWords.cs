using System.Globalization;
using Aml.Core.PublicTextReading.Digest;
using static Aml.Core.Cases.Explanation.SummarySentences;

namespace Aml.Core.Cases.Report;

internal static class NewsAnswerWords
{
    public const string Medium = "新聞來源";
    public const string PublishedOn = "新聞發布日期";
    public const string Gist = "事件核心摘要";
    public const string Parties = "涉案實體資訊";
    public const string Offences = "犯罪類型與手法描述";
    public const string Place = "事件地點與背景資訊";
    public const string Happened = "事件發生日期";

    public static string Block(int number) => string.Create(CultureInfo.InvariantCulture, $"B｜新聞 {number}　P10–P16");

    public const string NoPublicationDate = "發布日期：未讀出，請看原文";

    public static string Published(string date) => date.Count(c => c == '-') switch
    {
        0 => date + "（只載到年）",
        1 => date + "（只載到月）",
        _ => date,
    };

    public static string PersonOfTheList(string? name) => "名單人物" + name;

    public static string NothingOfPerson(string person, string cite) => $"報導中未讀到{person}本人的偵查、起訴、判決等事件{cite}。";

    public static string PersonAbsent(string cite) => $"報導中未讀到名單人物姓名{cite}。";

    public static string PersonUnsettled(string person, string cite) => $"報導提到{person}，但所載事件的對象待核，未認定為其本人{cite}。";

    public static string More(int events) => string.Create(CultureInfo.InvariantCulture, $"另有 {events} 項見引用來源的原句");

    public static string LeadOf(string quote, string cite) => $"報導原句：「{quote}」{cite}。";

    public static string GainsOf(IEnumerable<string> gains) => $"報導所載涉案金額（未認定屬於誰）：{Join(gains)}";

    public static string Other(string name) => name + "（其他人）";

    public static string SameSurname(string name) => name + "（與名單人物同姓的匿稱，是否同一人待核）";

    public const string NoPart = "未讀到本人的案件事件";
    public const string PartUnsettled = "報導載有案件事件，但對象待核，未認定為其本人";

    public static string OfActor(string actor, string told) => $"{actor} {told}";

    public static string Titled(string title) => $"報導標題「{title}」。";

    public const string Appealable = "報導載明可上訴";

    public static string ByModel(string told) => $"新聞模型補充（規則未讀出，僅供參考）：{told}。";

    public static string CheckTheOrder(string told) => $"請核對先後順序與原文（新聞模型讀出同一程序的不同狀態，僅供參考）：{told}";

    public static string ModelStep(string step, string? certainty) => certainty is null ? step : step + InBrackets(certainty);

    public static string Part(string person, IEnumerable<string> told) => JoinParts(told) is { Length: > 0 } said ? $"{person}：{said}" : person;

    public static string AlsoNamed(IEnumerable<string> names) => $"報導另提到（未讀出其與案件的關係）：{Join(names)}";

    public static string Employers(IEnumerable<string> names) => $"報導所載任職機構：{Join(names)}";

    public static string FirmsByModel(IEnumerable<string> names) => $"報導提到的公司或機構（新聞模型讀出，僅供參考）：{Join(names)}";

    public static string PointedAtByModel(string question, IEnumerable<string> quotes) =>
        $"語言模型指出可能寫到{question}的報導原句（請自行判讀，未認定是誰的行為）：{Sentences(quotes)}";

    public const string NoFirms = "涉案公司或機構：未讀出，請看原文";
    public const string NoPeople = "涉案人物：未讀出，請看原文";

    public static string OffencesOf(string person, IEnumerable<string> offences, IEnumerable<string> categories) =>
        $"{person}：{Join(offences)}{(Join(categories) is { Length: > 0 } kinds ? InBrackets("風險類別：" + kinds) : "")}";

    public static string SharedSentence(string person, IEnumerable<string> offences) => $"{person}：同句所載 {Join(offences)}；該句另載其他人或對象待核的事件，罪名歸屬依下列原句認定";

    public const string NoOffences = "罪名：未讀出，請看原文";

    public static string Deeds(IEnumerable<string> quotes) => $"報導原句：{Sentences(quotes)}";

    private static string Sentences(IEnumerable<string> quotes) => string.Concat(quotes.Select(q => $"「{q}」"));

    public static string NoDeeds(string title) => $"行為手法：未讀出，請看原文{(title.Length > 0 ? $"（報導標題「{title}」）" : "")}";

    public static string Agencies(IEnumerable<string> agencies) => $"報導所載承辦或裁判機關：{Join(agencies)}（機關所在，不是當事人地址）";

    public const string NoAgencies = "承辦或裁判機關：未讀出，請看原文";
    public const string NoPlace = "行為發生地：未讀出，請看原文";

    public static string Dated(string date, string? written) => written is null || written == date ? date : $"{date}（原文「{written}」）";

    public static string Undated(string? written) => $"「{written}」（無法換算日期）";

    public static string On(string steps, string date) => $"{steps} {date}";

    public static string DatesOf(string person, IEnumerable<string> dates) => $"{person}：{JoinParts(dates)}";

    public const string NoEventDates = "事件日期：未讀出，請看原文";
    public const string PersonUndated = "名單人物的事件日期：未讀出，請看原文";
    public const string ProcedureDates = "以上是偵查、起訴、判決等程序的日期；行為發生日期未讀出";

    public const string FirmNotRead = "此來源只用於比對公司名稱，未讀取事件，請看原文";

    public static string? NewsNotRead(UnreadNews? news) => news is { } unread ? NewsSummaryWords.NotRead(unread) + "，請看原文" : null;

    public static string FirmOfTheList(string? name) => $"公司「{name}」（只比對名稱，未確認事件屬於此公司）";
}
