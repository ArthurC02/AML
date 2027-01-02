using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests;

internal static class NewsCaseTexts
{
    private const string Judgment = """
        臺灣臺北地方法院刑事判決
        被　　告　林美玲
        被　　告　王大明
        上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：
        主　文
        林美玲犯詐欺取財罪，處有期徒刑一年。
        王大明無罪。
        理　由
        被告林美玲向被害人佯稱投資獲利，致被害人陷於錯誤而匯款。被告王大明被訴部分，不能證明其犯罪。
        """;

    private static readonly Dictionary<string, string> Texts = new()
    {
        ["judgment"] = Judgment,
        ["victim"] = "王大明涉嫌以假投資詐騙，檢方已起訴王大明。被害人林美玲表示遭騙新臺幣一百萬元。",
        ["group"] = "警方昨日逮捕林美玲等3人，全案依詐欺罪嫌移送臺北地檢署偵辦。",
        ["dismissed"] = "林美玲涉嫌詐欺一案，檢察官偵查後認罪嫌不足，對林美玲為不起訴處分。",
        ["sentence"] = "林美玲因詐欺遭檢方起訴，臺北地院判林美玲有期徒刑二年。",
        ["acquitted"] = "林美玲被訴詐欺一案，臺北地院審理後判林美玲無罪。",
        ["reversed"] = "林美玲一審遭判處有期徒刑二年，二審改判無罪。",
        ["wanted"] = "林美玲涉嫌詐欺，棄保潛逃，臺北地檢署已對林美玲發布通緝。",
        ["relative"] = "林美玲的丈夫王大明涉嫌詐欺，王大明遭檢方起訴。",
    };

    public static (Dictionary<string, string> Files, CaseInput Input) CaseWith(string key)
    {
        var files = GoldenCaseFiles.IndictedGc02();
        var read = TxtCaseReader.ReadFiles(files);
        return (files, read with { NewsByProfileId = read.NewsByProfileId.ToDictionary(n => n.Key, n => (IReadOnlyList<NewsItem>)[.. n.Value.Select(v => v with { Text = Texts[key].ReplaceLineEndings("\n") })]) });
    }
}
