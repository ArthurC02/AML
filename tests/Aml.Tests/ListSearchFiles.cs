namespace Aml.Tests;

/// <summary>
/// Invented export files for the list search (identity-adjudication.md#retrieval-modes): a customer with an EMPTY candidate
/// table, so every hit comes from the list database, and list Profiles in the vendor's .txt layout. House example 張文華.
/// </summary>
internal static class ListSearchFiles
{
    /// <summary>A Taiwan national ID with a valid check digit.</summary>
    public const string NationalId = "A123456789";

    public const string Dob = "1980/5/20";

    /// <summary>
    /// Case information with the screened name and the candidate rows given (none by default), the customer file and the
    /// contact file. A legal person (<paramref name="taxId"/> given) is 法人 with that 稅號/統一編號.
    /// </summary>
    public static Dictionary<string, string> Case(string localName, string englishName = "-", string? nationalId = null, string[]? tableRows = null,
        string? taxId = null) => new()
        {
            ["客戶-背景資料.txt"] = "基本資料\n客戶號碼\nC1234567\n性別\n" + (taxId is null ? "男" : "-") + "\n稅號/統一編號\n" + (taxId ?? "-") + "\n客戶名稱\n" + englishName
            + "\n出生日期\n" + (taxId is null ? Dob : "-")
            + "\n證件種類\n身分證統一編號\n國籍 1\nTaiwan\n發照地\n-\n本地名稱\n" + localName + "\n證件號碼\n" + (nationalId ?? "-")
            + "\n國籍 2\n-\n詳細資料\n客戶類型\n" + (taxId is null ? "個人" : "法人") + "\n職業\n服務業(7)\n",
            ["客戶-聯絡資料.txt"] = "永久地址(國家)\n地址\n臺北市中正區範例路1號\n國家\nTaiwan\n",
            ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + $"1\t{localName}\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
            + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
            + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + string.Concat((tableRows ?? []).Select((id, i) => $"{i + 1}\t{localName}\t100\tDJ PRIMARY\t{id}\t-\t-\t-\t不是\t\t\t\n")),
        };

    /// <summary>An entity Profile holding a Taiwan registration number, labelled a uniform number unless <paramref name="label"/>
    /// says otherwise; none when <paramref name="registrationNumber"/> is null.</summary>
    public static string EntityProfile(string id, string name, string? registrationNumber, string label = "統一編號", string country = "Taiwan") =>
        $"Profile_ID:\t{id}\n記錄類型:\tEntity\n狀態:\tActive\n關鍵字:\tFraud\n"
        + $"主要名稱:\n編號\t名字\t姓\nOSN\t{name}\n"
        + (registrationNumber is null ? "" : $"身分證明:\n編號\t類型\t號碼\t國家\n1\t{label}\t{registrationNumber}\t{country}\n")
        + "類別:\n編號\t描述1\t描述2\n1\tSpecial Interest Person (SIP)\tFraud\n";

    public static string FileName(string id) => $"名單資料_{id}.txt";

    /// <summary>A person Profile: Chinese names, romanized names as "Given|Surname", an optional Taiwan national ID, the customer's DOB.</summary>
    public static string Profile(string id, string[] chinese, string[] roman, string? nationalId = null, string dob = Dob)
    {
        var names = roman.Select((n, i) => $"{i + 1}\t{n.Split('|')[0]}\t{n.Split('|')[1]}").Concat(chinese.Select(n => $"OSN\t{n}"));
        return $"Profile_ID:\t{id}\n記錄類型:\tPerson\n性別:\tMale\n已故?:\tFalse\n狀態:\tActive\n關鍵字:\tFraud\n"
            + "主要名稱:\n編號\t名字\t姓\n" + string.Concat(names.Select(n => n + "\n"))
            + "國家資料:\n編號\t類型\t國家\n1\tCitizenship\tTaiwan\n"
            + $"日期:\n編號\t類型\t日期\n1\tDate of Birth\t{dob}\n"
            + (nationalId is null ? "" : $"身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\t{nationalId}\tTaiwan\n")
            + "類別:\n編號\t描述1\t描述2\n1\tSpecial Interest Person (SIP)\tFraud\n";
    }
}
