using System.Globalization;
using Aml.Core.PublicTextReading.Digest;
using static Aml.Core.Cases.Explanation.SummarySentences;

namespace Aml.Core.Cases.Report;

internal static class SourceAnswerWords
{
    public const string SourceName = "來源名稱正確";
    public const string Traceable = "原始來源可追溯";
    public const string Quoted = "引用與原文一致";
    public const string Related = "與對象及案件相關";
    public const string Trusted = "來源可信";
    public const string NothingInvented = "來源、網址及引用無虛構";

    public static string Block(int number) => string.Create(CultureInfo.InvariantCulture, $"C｜引用來源 {number}　P17–P22（含 AI 新增引用）");

    public const string CourtSystem = "司法院裁判書系統";
    public const string NoPublisher = "未載明媒體或發布單位";
    public const string NoTitle = "標題未提供";

    public static string At(string name, string? host) => $"{name}{InBrackets(host)}";

    public static string Site(string? host) => $"網站 {host}（只有網址，未讀出媒體名稱）";

    public static string Titled(string medium, string title) => $"{medium}「{title}」";

    public static string Judgment(string id) => $"{CourtSystem}，裁判書編號 {id}";

    public const string Notes = "名單供應商的名單附註（Watchlist ProfileNotes）";

    public const string NotesHeld = "名單附註，隨名單資料提供";
    public const string TextAttached = "原文全文附於案件資料，已讀入；未另行開啟網頁";
    public const string LoginOnly = "網址須登入才能開啟，未讀取";
    public const string NotAsked = "本案未開啟此網址";
    public const string ExcludedByTheList = "名單資料已可判定非同一人，未讀取此新聞";
    public const string StillRead = "網頁仍在讀取，本報告產生時尚未讀入";

    public static string Opened(string? on) => $"已開啟並讀入原文{(on is null ? "" : InBrackets("取得日期 " + on))}";

    public const string NotOpened = "系統未能取得網頁內容，請自行開啟網址查看";

    public static string NotUsed(string why) => $"未能開啟或讀入{InBrackets(why)}";

    public static string NothingToOpen(string? given) => given is null ? "沒有可開啟的網頁" : "所附網址不完整或無法辨識，未開啟";

    public static string Origin(string medium, string trace) => $"原始出處：{medium}。{trace}。";

    public static string TraceByList(string key) => $"可追溯：名單 {key} 的附註";

    public static string TraceByUrl(bool read) => read ? "可追溯：有網址，且已讀入原文" : "有網址可追溯，但本報告未讀入原文";

    public static string TraceByText(string id) => $"未附網址；可由附於案件的原文追溯（來源編號 {id}）";

    public const string NoTrace = "無法追溯：未附可用的網址，也未附原文";

    public const string NothingQuoted = "未讀入原文，本報告沒有引用其內文。";
    public const string NoSentence = "原文已讀入，但未讀到偵查、起訴、判決等事件的句子，本報告沒有引用其內文。";
    public const string FirmQuotesNothing = "此來源只用於比對公司名稱，本報告沒有引用其內文。";

    public static string UnreadQuotesNothing(UnreadNews unread) => $"原文已附於案件，{NewsSummaryWords.NotRead(unread)}，本報告沒有引用其內文。";

    public static string UnreadNamesUnknown(UnreadNews unread) => $"原文{NewsSummaryWords.NotRead(unread)}，未能確認是否提到名單人物，請看原文。";

    public static string Quotes(IEnumerable<string> quotes) => string.Join('\n', quotes.Select(q => $"「{q}」"));

    public static string Opening(string quote, bool whole) => $"「{quote}」{(whole ? "" : "（以下略，全文見名單附註）")}";

    public static string Names(string person, int mentions) => string.Create(CultureInfo.InvariantCulture, $"原文載有名單人物姓名「{person}」（出現 {mentions} 次）");

    public static string SurnameOnly(IEnumerable<string> forms) => $"原文未載名單人物全名，只有同姓匿稱「{Join(forms)}」，是否為同一人待核。";

    public const string NamesNobody = "原文未讀到名單人物姓名，與對象是否相關請看原文。";

    public const string TellsOfPerson = "，並載有此人的案件事件。";
    public const string TellsOfNobodySettled = "；所載案件事件的對象待核。";
    public const string TellsOfOthers = "；所載案件事件的當事人是其他人或未指明，未認定為名單人物。";
    public const string TellsNoEvent = "；未讀到偵查、起訴、判決等事件。";

    public static string FirmOnDocument(string? name) => $"此來源列有公司「{name}」；只比對名稱，未確認事件屬於此公司。";

    public static string OfTheList(string? name, string key) => $"名單供應商為名單人物「{name}」（{key}）所寫的附註。";

    public static string ListedFor(string? name) => $"名單列為名單人物「{name}」的資料來源；未讀入原文，未能確認原文是否提到此人。";

    public const string Court = "可信：政府或法院，司法院公開的裁判書。";
    public const string ListProvider = "名單供應商自行撰寫的內容，不是原始文件。";

    public static string Government(string? host) => $"可信：政府或法院的網站（{host}）。";

    public static string OfficialPublisher(string publisher) => $"可信：政府或法院（依所載發布單位：{publisher}）。";

    public static string Credible(string medium) => $"可信：{medium}。不在已知的論壇、社群與部落格網站之列；是否為廣告內容請看原文。";

    public static string OpenPosting(string medium) => $"不視為可信：{medium}，屬論壇、社群或部落格，內容由使用者自行張貼，須由審查人員確認。";

    public const string PublisherUnknown = "無法判定：未載明媒體或發布單位，也未附網址，由審查人員確認。";

    public static string Address(string? given) => $"網址：{given ?? "未附"}";

    public static string QuoteCount(int count) => count == 0 ? "沒有引用句" : string.Create(CultureInfo.InvariantCulture, $"引用 {count} 句，均照錄讀入的原文");
}
