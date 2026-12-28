using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

internal static class RelatedPartyFiles
{
    public const string RefA = "R0000001";
    public const string RefB = "R0000002";
    public const string PersonPid = "79000101";
    public const string FirmPid = "79000102";

    public const string PersonProfileA =
        "Profile_ID:\t" + PersonPid + "\n記錄類型:\tPerson\n性別:\tMale\n已故?:\tFalse\n狀態:\tActive\n"
        + "主要名稱:\n編號\t名字\t姓\n1\tWen-hua\tChang\nOSN\t張文華\n"
        + "日期:\n編號\t類型\t日期\n1\tDate of Birth\t05-Mar-1970\n"
        + "國家資料:\n編號\t類型\t國家\n1\tCitizenship\tTaiwan\n"
        + "身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\tF131104093\tTaiwan\n"
        + "類別:\n編號\t描述1\t描述2\n1\tRelative or Close Associate (RCA)\t-\n";

    public static string PersonA(string reference = RefA) => Block(reference, "張文華", "男", "1970/3/5", "Taiwan", "身分證統一編號", "F131104093", "個人", "台北市中正區重慶南路一段100號");
    public static string PersonB(string reference = RefB, string name = "林美玲") => Block(reference, name, "女", "1982/11/20", "Japan", "身分證統一編號", "A223456781", "個人", "高雄市苓雅區四維三路2號");
    public static string FirmA(string reference = RefA, string docType = "統一編號", string issuing = "[TW] Taiwan", string type = "法人") =>
        Block(reference, "鼎盛資產管理股份有限公司", "-", "1998/4/1", "Taiwan", docType, "53917462", type, "台北市信義區松仁路1號", issuing);
    public static string FirmB(string reference = RefB) => Block(reference, "宏遠投資股份有限公司", "-", "2005/6/7", "Taiwan", "統一編號", "24536817", "法人", "台中市西屯區台灣大道三段99號");

    public static string Unreferenced(string block) => block[(block.IndexOf("姓名/名稱", StringComparison.Ordinal))..];

    private static string Block(string reference, string name, string gender, string dob, string nationality, string docType, string doc, string type, string address, string issuing = "[TW] Taiwan") =>
        $"參考號碼 ：\n{reference}\n姓名/名稱 ：\n{name}\n性別 ：\n{gender}\n出生日期 ：\n{dob}\n國籍 ：\n{nationality}\n"
        + $"證件種類 ：\n{docType}\n證件號碼 ：\n{doc}\n發照地 ：\n{issuing}\n類型 ：\n{type}\n永久地址 1 ：\n{address}\n";

    public static string CaseTable(string subjectName, string? reference, string pid) =>
        "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
        + $"1\t{subjectName}\t配偶\t{reference ?? "-"}\t姓名/名稱\t-\n\n疑似符合的名單資料\n"
        + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
        + $"1\t{subjectName}\t100\tDJ PRIMARY\t{pid}\t-\t-\t-\t是\t\t\t\n";

    public static CaseInput Read(string relatedFile, string? reference = RefB, string subjectName = "林美玲", string pid = PersonPid, string? profile = null) =>
        TxtCaseReader.ReadFiles(new Dictionary<string, string>
        {
            ["案件資訊.txt"] = CaseTable(subjectName, reference, pid),
            ["客戶-關聯人背景資料.txt"] = relatedFile,
            [$"名單資料_{pid}.txt"] = profile ?? (pid == PersonPid ? PersonProfileA : ListSearchFiles.EntityProfile(FirmPid, "鼎盛資產管理股份有限公司", "53917462")),
        });
}
