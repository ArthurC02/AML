using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests;

internal static class RealShapeFiles
{
    public const string Pid = "79000001", Hant = "鍾語蘭", NewsFile = $"新聞資訊_{Pid}.txt", NamesRows = $"1\tYu-lan\tChung\nOSN\t{Hant}";

    public const string NotesLine = "Watchlist ProfileNotes: Last Reviewed Date: 14-Sep-2026 Record Status: Updated Keywords: breach of trust, forgery "
        + "People mentioned: Wang Da-wei Companies mentioned: Sample Land Co.; Sample Holdings Co. "
        + "Profile: Chung Yu-lan was one of eight individuals charged by the Sample District Prosecutors Office on September 11, 2026. "
        + "Associated Entity Details: Sample Land Co. (Chairman)";

    private const string CaseTable =
        "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
        + "1\t" + Hant + "\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
        + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
        + "1\t" + Hant + "\t100\tDJ PRIMARY\t" + Pid + "\t未符合\t-\t年齡不符\t不是\t\t\t\n"
        + "2\t钟语兰\t100\tDJ ALT\t" + Pid + "\t未符合\t-\t年齡不符\t不是\t\t\t\n";

    public static string Customer(string alias = "LAN LAN", string title = "", string birthPlace = "臺北市") => string.Join('\n',
        "基本資料", "客戶號碼", "C1234567", "客戶別名", alias, "性別", "女", "客戶名稱", "CHUNG YU LAN", "出生日期", "1975/7/15",
        "證件種類", "身分證統一編號", "國籍 1", "Taiwan", "發照地", "[TW] Taiwan", "本地名稱", Hant, "出生地點", birthPlace, "證件號碼", "A223456788",
        "國籍 2", "-", "詳細資料", "客戶類型", "個人", "職業", "學生(1)", "職稱", title, "稅號/統一編號", "12345678", "年收入", "0") + "\n";

    public static string Profile(string notes = NotesLine, string deceased = "False") => string.Join('\n',
        $"Profile_ID:\t{Pid}", "記錄類型:\tPerson", "性別:\tFemale", $"已故?:\t{deceased}", "狀態:\tActive", "主要名稱:", "編號\t名字\t姓", NamesRows,
        "國家資料:", "編號\t類型\t國家", "1\tCountry of Reported Allegation\tTaiwan", "2\tResident of\tJapan", "3\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFinancial Crime", notes) + "\n";

    public static CaseInput Read(string? profile = null, string? customer = null, params (string File, string Text)[] news)
    {
        var files = news.ToDictionary(n => n.File, n => n.Text);
        files["客戶-背景資料.txt"] = customer ?? Customer();
        files["案件資訊.txt"] = CaseTable;
        if (!files.Keys.Any(f => f.StartsWith("名單資料_", StringComparison.Ordinal))) files[$"名單資料_{Pid}.txt"] = profile ?? Profile();
        return TxtCaseReader.ReadFiles(files);
    }

    public static SourceProfile Of(string profile) => Read(profile).Profiles[new(Pid)];
}
