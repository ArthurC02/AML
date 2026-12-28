using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class MatchWeightCaseTests
{
    private static readonly FellegiSunterParameters Set = new FellegiSunterParameters
    {
        Version = "fs-test-1",
        NoMatchAtOrBelow = -6,
        MatchAtOrAbove = 10,
        Levels = new Dictionary<string, FellegiSunterLevel>
        {
            ["NAME:EXACT"] = new(0.8, 0.0125),
            ["NAME:PARTIAL_NEAR"] = new(0.2, 0.4),
            ["NAME:PARTIAL_FAR"] = new(0.1, 0.8),
            ["NATIONALITY:EXACT"] = new(0.8, 0.2),
            ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8),
            ["DATE_OF_BIRTH:YEAR"] = new(0.8, 0.1),
            ["DATE_OF_BIRTH:DAY"] = new(0.8, 0.0125),
            ["DOCUMENT:AGREES"] = new(0.8, 0.0125),
        },
    }.Validated();

    private static readonly DateOnly AsOf = new(2026, 12, 3);

    private static CaseInput ConcludingCase(string given = "Wen-ming", string country = "Japan", string? born = null) => TxtCaseReader.ReadFiles(new Dictionary<string, string>
    {
        ["客戶-背景資料.txt"] = string.Join('\n',
            "基本資料", "客戶號碼", "C1234567", "客戶別名", "-", "性別", "-", "客戶名稱", "Chang Wen-hua", "出生日期", "1980/5/20",
            "證件種類", "-", "國籍 1", "Taiwan", "發照地", "-", "本地名稱", "張文華", "出生地點", "-", "證件號碼", "-", "國籍 2", "-",
            "詳細資料", "客戶類型", "個人", "職業", "服務業(7)", "職稱", "", "稅號/統一編號", "-", "年收入", "0") + "\n",
        ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + "1\tChang Wen-hua\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n"
            + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
            + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + "1\tChang Wen-ming\t90\tDJ PRIMARY\t90000071\t-\t-\t-\t不是\t\t\t\n",
        ["名單資料_90000071.txt"] = string.Join('\n',
            "Profile_ID:\t90000071", "記錄類型:\tPerson", "已故?:\tFalse", "狀態:\tActive",
            "主要名稱:", "編號\t名字\t姓", $"1\t{given}\tChang",
            "國家資料:", "編號\t類型\t國家", $"1\tCitizenship\t{country}",
            born is null ? "" : $"日期:\n編號\t類型\t日期\n1\tDate of Birth\t{born}",
            "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud") + "\n",
    });

    [Fact]
    public void A_concluding_match_is_explained_and_scored()
    {
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var input = ConcludingCase("Wen-huai", "Taiwan", "1980/5/20");
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: IdentityRules.Weighing(set));
        var identity = Assert.Single(analysis.Alerts).Identity;
        Assert.Equal((IdentityDecision.Match, (int?)null, ReasonCodes.FsWeightMatch), (identity.Decision, identity.Stage3Row, identity.ReasonCodes[0]));

        var alert = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: IdentityRules.Weighing(set)).Alerts);
        Assert.Equal("比對權重判定是同一人（FS_WEIGHT_MATCH）：相符的證據為國籍（NATIONALITY:EXACT，2.00）、出生日期（DATE_OF_BIRTH:DAY，6.00）；"
            + "總權重 7.00，不低於門檻 5.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "佐證：出生日期（DATE_OF_BIRTH，強度 HIGH）。", alert.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：是同一人（MATCH），比對權重達門檻，有高強度佐證且沒有反面證據（FS_WEIGHT_MATCH）；", alert.Summary.Conclusion, StringComparison.Ordinal);

        Assert.Equal([ReasonCodes.FsWeightMatch], alert.EvidenceScore!.Identity.Applied);
        Assert.Equal(25m, alert.EvidenceScore.Identity.Total);
        CodeCatalogAssert.AssertKnown(input, analysis);
    }

    [Fact]
    public void A_concluding_no_match_is_explained_scored_and_names_its_parameters()
    {
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: IdentityRules.Weighing(Set));
        var identity = Assert.Single(analysis.Alerts).Identity;
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch), (identity.Decision, identity.ReasonCodes[0]));

        var alert = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: IdentityRules.Weighing(Set)).Alerts);
        Assert.Equal("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "除姓名、國籍、性別等前提條件外，沒有任何佐證。雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。", alert.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：不是同一人（NO_MATCH，比對權重 FS_WEIGHT_NO_MATCH）；", alert.Summary.Conclusion, StringComparison.Ordinal);

        Assert.Equal([ReasonCodes.FsWeightNoMatch], alert.EvidenceScore!.Identity.Applied);
        CodeCatalogAssert.AssertKnown(input, analysis);

        Assert.Equal(("fs-test-1", "fs-synthetic-2-t1"),
            (AnalysisLineage.Of(input, [], AsOf, "test", IdentityRules.Weighing(Set)).MatchWeightParameters, AnalysisLineage.Of(input, [], AsOf, "test", IdentityRules.Default).MatchWeightParameters));
    }

    [Fact]
    public void A_borrowed_term_says_whose_parameters_it_takes()
    {
        var levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels) { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8) };
        levels.Remove("NAME:PARTIAL_FAR");
        var set = (Set with { Version = "fs-test-borrow", Levels = levels }).Validated();
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: IdentityRules.Weighing(set));

        var alert = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: IdentityRules.Weighing(set)).Alerts);
        Assert.StartsWith("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00，沿用 NAME:PARTIAL_NEAR 的參數）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-borrow）；", alert.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
    }
}
