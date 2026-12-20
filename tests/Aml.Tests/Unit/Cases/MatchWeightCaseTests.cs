using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// What a pair the Fellegi-Sunter match weight concludes shows on its Case (identity-adjudication.md#calibration-weight): the
/// explanation, the evidence score, the catalog, the lineage and the Case status. Expected values are computed by hand from
/// <see cref="Set"/>, whose ratios are powers of two. The weight itself: Unit/IdentityAdjudication/MatchWeightTests.
/// </summary>
[Unit(typeof(ExplanationBuilder), typeof(CaseAnalyzer), typeof(CodeCatalog))]
public class MatchWeightCaseTests
{
    // log2(m/u): NAME:EXACT 6, NAME:PARTIAL_NEAR −1, NAME:PARTIAL_FAR −3, NATIONALITY:EXACT 2, NATIONALITY:DIFFERENT −6,
    // DATE_OF_BIRTH:YEAR 3, DATE_OF_BIRTH:DAY 6, DOCUMENT:AGREES 6. Every other level is unweighted (0). NO_MATCH at or
    // below −6; MATCH at 10 or more. NAME:EXACT's u comes from the name statistics only for a Han name of a TW customer.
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
        // The name one letter off, so the direct name and birth match does not apply: NAME:PARTIAL_NEAR −1 (not informative
        // at −2), NATIONALITY:EXACT 2, DATE_OF_BIRTH:DAY 6: total 7, at or above 5.
        var set = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };
        var input = ConcludingCase("Wen-huai", "Taiwan", "1980/5/20");
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: new(matchWeight: set));
        var identity = Assert.Single(analysis.Hits).Identity;
        Assert.Equal((IdentityDecision.Match, (int?)null, ReasonCodes.FsWeightMatch), (identity.Decision, identity.Stage3Row, identity.ReasonCodes[0]));

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: new(matchWeight: set)).Hits);
        Assert.Equal("比對權重判定是同一人（FS_WEIGHT_MATCH）：相符的證據為國籍（NATIONALITY:EXACT，2.00）、出生日期（DATE_OF_BIRTH:DAY，6.00）；"
            + "總權重 7.00，不低於門檻 5.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "佐證：出生日期（DATE_OF_BIRTH，強度 HIGH）。", hit.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：是同一人（MATCH），比對權重達門檻，有高強度佐證且沒有反面證據（FS_WEIGHT_MATCH）；", hit.Summary.Conclusion, StringComparison.Ordinal);

        // The weight's conclusion is the rules'; the evidence score lists the deciding code beside the points, so a reader
        // sees why 25 points stand beside MATCH.
        Assert.Equal([ReasonCodes.FsWeightMatch], hit.EvidenceScore!.Identity.Applied);
        Assert.Equal(25m, hit.EvidenceScore.Identity.Total);
        CodeCatalogAssert.AssertKnown(input, analysis);
    }

    [Fact]
    public void A_concluding_weight_is_explained_scored_catalogued_and_closes_the_case()
    {
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: new(matchWeight: Set));
        var identity = Assert.Single(analysis.Hits).Identity;
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch), (identity.Decision, identity.ReasonCodes[0]));

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: new(matchWeight: Set)).Hits);
        Assert.Equal("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-1）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。"
            + "除姓名、國籍、性別等前提條件外，沒有任何佐證。雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。", hit.Summary.KeyEvidenceOrGaps);
        Assert.StartsWith("身分判斷：不是同一人（NO_MATCH，比對權重 FS_WEIGHT_NO_MATCH）；", hit.Summary.Conclusion, StringComparison.Ordinal);

        Assert.Equal([ReasonCodes.FsWeightNoMatch], hit.EvidenceScore!.Identity.Applied);

        CodeCatalogAssert.AssertKnown(input, analysis);
        Assert.Equal(("IDENTITY_REASON", "IDENTITY_REASON"),
            (CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)?.Kind, CodeCatalog.Find(ReasonCodes.FsWeightMatch)?.Kind));
        // The guards' levels are the set's: each text names the set in force and its default, and states no default as fixed.
        foreach (var code in new[] { ReasonCodes.FsWeightNoMatch, ReasonCodes.FsWeightMatch })
        {
            var text = CodeCatalog.Find(code)!.Description;
            Assert.Contains("取自生效中的參數集（Identity:FellegiSunterParameters，預設為內建的 fs-synthetic-2-t1：由合成案件訓練的 fs-synthetic-2 加上依既有資料統計訂定的上限門檻 23.61，使用者 2026-12-06，沒有下限門檻）", text, StringComparison.Ordinal);
            Assert.DoesNotContain("預設 -1", text, StringComparison.Ordinal);
            Assert.Contains("不利門檻（必須低於 0）", text, StringComparison.Ordinal);
            Assert.EndsWith(code == ReasonCodes.FsWeightNoMatch ? "只有另行提供設有下限門檻的參數集時才會出現此碼。" : "版本記在沿革；各參數的允許範圍見規格的參數表。", text, StringComparison.Ordinal);
        }
        Assert.Contains("下限門檻（必須低於 0）", CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)!.Description, StringComparison.Ordinal);
        Assert.Contains("姓名以外的不利證據不全依據同一份文件（見 FS_WEIGHT_NEGATIVES_ONE_DOCUMENT）", CodeCatalog.Find(ReasonCodes.FsWeightNoMatch)!.Description, StringComparison.Ordinal);
        Assert.Equal("IDENTITY_REASON", CodeCatalog.Find(ReasonCodes.FsWeightNegativesOneDocument)?.Kind);
        Assert.Contains("上限門檻（必須高於 0）", CodeCatalog.Find(ReasonCodes.FsWeightMatch)!.Description, StringComparison.Ordinal);
        Assert.Contains("至少一項佐證在參數集列為具區辨力的證據群組（預設為前提條件與新聞所載值以外的所有群組", CodeCatalog.Find(ReasonCodes.FsWeightMatch)!.Description, StringComparison.Ordinal);

        Assert.Equal(("fs-test-1", "fs-synthetic-2-t1"),
            (AnalysisLineage.Of(input, [], AsOf, "test", new(matchWeight: Set)).MatchWeightParameters, AnalysisLineage.Of(input, [], AsOf, "test").MatchWeightParameters));
    }

    // A set without NAME:PARTIAL_FAR whose NAME:PARTIAL_NEAR weighs log2(0.1/0.8) = −3: the far name borrows it, and the
    // explanation names the level it borrows from; the total and the threshold are as above.
    [Fact]
    public void A_borrowed_term_says_whose_parameters_it_takes()
    {
        var levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels) { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8) };
        levels.Remove("NAME:PARTIAL_FAR");
        var set = (Set with { Version = "fs-test-borrow", Levels = levels }).Validated();
        var input = ConcludingCase();
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf, rules: new(matchWeight: set));

        var hit = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: AsOf, rules: new(matchWeight: set)).Hits);
        Assert.StartsWith("比對權重判定不是同一人（FS_WEIGHT_NO_MATCH）：不利的證據為姓名（NAME:PARTIAL_FAR，-3.00，沿用 NAME:PARTIAL_NEAR 的參數）、國籍（NATIONALITY:DIFFERENT，-6.00）；"
            + "總權重 -9.00，不高於門檻 -6.00（參數版本 fs-test-borrow）；", hit.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
    }
}
