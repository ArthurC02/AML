namespace Aml.Tests;

internal static class CaseTable
{
    private const string Heading = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n";

    private const string ListHeading = "\n疑似符合的名單資料\n編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n";

    public static string Of(string detected, params IEnumerable<string> candidates) =>
        $"{Heading}1\t{detected}\n{ListHeading}{string.Concat(candidates.Select((row, i) => $"{i + 1}\t{row}\n"))}";

    public static string Customer(string name) => $"{name}\t客戶\t-\t客戶名稱\t-";

    public static string RelatedParty(string name, string reference) => $"{name}\t配偶\t{reference}\t姓名/名稱\t-";

    public static string Candidate(string name, string profileId) => $"{name}\t100\tDJ PRIMARY\t{profileId}\t-\t-\t-\t不是\t\t\t";
}
