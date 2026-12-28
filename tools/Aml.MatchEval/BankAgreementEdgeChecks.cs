using Aml.Core.IdentityAdjudication;

namespace Aml.MatchEval;

internal static partial class BankAgreementCheck
{
    private static readonly string[] FlatDecisions = ["MATCH", "REVIEW"];
    private static readonly (int Edge, int Match, int MatchOpposite, int MatchBlocked, int NoMatch, int NoMatchOpposite, int NoMatchBlocked)[] CurveEdges =
    [
        (-1, 3, 2, 1, 1, 0, 0),
        (0, 2, 1, 0, 2, 1, 0),
        (1, 2, 1, 0, 2, 1, 1),
        (2, 0, 0, 0, 3, 1, 1)
    ];

    private static void CheckFlatWeights(DirectoryInfo scratch, DirectoryInfo root)
    {
        var parameters = Path.Combine(scratch.FullName, "weights.json");
        File.WriteAllText(parameters, """{"version":"flat","noMatchAtOrBelow":null,"matchAtOrAbove":null,"levels":{}}""");
        var counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = root.FullName, ["asOf"] = AsOf, ["parameters"] = parameters }, CancellationToken.None));
        foreach (var decision in FlatDecisions)
        {
            Expect(counts, $"pair/weight/{decision}/0/符合", 1);
            Expect(counts, $"pair/weight-guard/MATCH/{decision}/fails/0/符合", 1);
            Expect(counts, $"pair/weight-curve/MATCH/{decision}/0/blocked", 2);
        }
    }

    private static void CheckSingleAndEntityCases(DirectoryInfo scratch)
    {
        var single = scratch.CreateSubdirectory("direct-single-case");
        var parameters = Path.Combine(scratch.FullName, "weights.json");
        CheckSingleCase(single);
        CheckNegativeWeightCase(single, parameters);
        CheckEntityCase(scratch);
    }

    private static void CheckSingleCase(DirectoryInfo single)
    {
        string RunSingle() => BankAgreement.Run(new Dictionary<string, string> { ["dir"] = single.FullName, ["asOf"] = AsOf }, CancellationToken.None);
        File.WriteAllText(Path.Combine(single.FullName, "客戶-背景資料.txt"), $"本地名稱\n{Name}\n客戶名稱\nChang Wen-Hua\n性別\n男");
        var counts = Parse(RunSingle());
        Expect(counts, "cases/unreadable", 1);
        Expect(counts, "cases/error/CaseInputException", 1);
        File.WriteAllText(Path.Combine(single.FullName, "案件資訊.txt"), $"編號\t名字\t資料類別\n1\t{Name}\t客戶\n疑似符合的名單資料\n"
            + "編號\t姓名/名稱\t名單資料編號\t全不符合\t全符合\t理由\tIs RCA?\tPEP\n"
            + $"1\t{Name}\t95000501\t未符合\t符合\t-\t不是\t否\n2\t{Name}\t95000502\t未符合\t未符合\t-\t不是\t否");
        foreach (var id in new[] { "95000501", "95000502" })
            File.WriteAllText(Path.Combine(single.FullName, $"名單資料_{id}.txt"), $"Profile_ID:\t{id}\n記錄類型:\tPerson\n性別:\tFemale\n"
                + "主要名稱:\n1\tWenhua\tZhang\nOSN\t章文華\n類別:\n1\tPolitically Exposed Person");
        var edgeReport = RunSingle();
        if (new[] { Name, "95000501", "95000502", "章文華", "Chang Wen-Hua", "Zhang", "Wenhua", single.FullName }.Any(edgeReport.Contains))
            throw new InvalidDataException("Private input appeared in single-Case counts.");
        CheckEdgeCounts(edgeReport);
    }

    private static void CheckEdgeCounts(string edgeReport)
    {
        var counts = Parse(edgeReport);
        Expect(counts, "pair/unlabelled/conflicting", 1);
        Expect(counts, "pair/identity/NO_MATCH/未符合", 1);
        Expect(counts, "pair/reason/NATIVE_NAME_CONFLICT/NO_MATCH/未符合", 1);
        Expect(counts, "pair/reason/GENDER_CONFLICT/NO_MATCH/未符合", 1);
        Expect(counts, "case/pep-rca/NOT_APPLICABLE/符合", 1);
        Expect(counts, "case-by-family/pep-rca/NOT_APPLICABLE/符合", 1);
    }

    private static void CheckNegativeWeightCase(DirectoryInfo single, string parameters)
    {
        File.AppendAllText(Path.Combine(single.FullName, "客戶-背景資料.txt"), "\n國籍 1\nTaiwan");
        File.WriteAllText(Path.Combine(single.FullName, "名單資料_95000502.txt"), "Profile_ID:\t95000502\n記錄類型:\tPerson\n"
            + "主要名稱:\n編號\t名字\t姓\n1\tWen-ming\tChang\n國家資料:\n編號\t類型\t國家\n1\tCitizenship\tJapan");
        File.WriteAllText(parameters, """{"version":"negative","noMatchAtOrBelow":-1,"matchAtOrAbove":null,"levels":{"NAME:PARTIAL_FAR":{"m":0.125,"u":0.5},"NATIONALITY:DIFFERENT":{"m":0.125,"u":0.5}}}""");
        var counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = single.FullName, ["asOf"] = AsOf, ["parameters"] = parameters }, CancellationToken.None));
        Expect(counts, "pair/deciding-rule/FS_WEIGHT_NO_MATCH/NO_MATCH/未符合", 1);
        Expect(counts, "pair/weight/REVIEW/-4/未符合", 1);
        Expect(counts, "pair/weight-guard/NO_MATCH/REVIEW/holds/-4/未符合", 1);
        Expect(counts, "pair/weight-curve/NO_MATCH/REVIEW/-4/concluded", 1);
    }

    private static void CheckEntityCase(DirectoryInfo scratch)
    {
        var entity = scratch.CreateSubdirectory("entity-registration");
        const string company = "範例驗證公司";
        File.WriteAllText(Path.Combine(entity.FullName, "客戶-背景資料.txt"),
            $"本地名稱\n{company}\n客戶類型\n法人\n國籍 1\nTaiwan\n稅號/統一編號\n24536817");
        File.WriteAllText(Path.Combine(entity.FullName, "案件資訊.txt"),
            $"編號\t名字\t資料類別\n1\t{company}\t客戶\n疑似符合的名單資料\n編號\t姓名/名稱\t名單資料編號\t全不符合\t全符合\t理由\tIs RCA?\n1\t{company}\t95000901\t符合\t符合\t-\t不是");
        File.WriteAllText(Path.Combine(entity.FullName, "名單資料_95000901.txt"),
            $"Profile_ID:\t95000901\n記錄類型:\tEntity\n主要名稱:\nOSN\t{company}\n身分證明:\n1\t統一編號\t24536817\tTaiwan");
        var counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = entity.FullName, ["asOf"] = AsOf }, CancellationToken.None));
        Expect(counts, $"pair/deciding-rule/{ReasonCodes.DirectEntityIdentifierMatch}/MATCH/符合", 1);
    }

    private static void CheckWeightCurveEdges()
    {
        var curve = new BankWeightCurve();
        curve.Add(IdentityDecision.Review, -1, true, true, false);
        curve.Add(IdentityDecision.Review, -0.25, false, true, true);
        curve.Add(IdentityDecision.Review, 1, true, false, true);
        curve.Add(IdentityDecision.Review, 1.75, true, true, false);
        var edgeCounts = new BankCounts();
        curve.Complete(edgeCounts);
        var counts = Parse(edgeCounts.Report());
        foreach (var (edge, match, matchOpposite, matchBlocked, noMatch, noMatchOpposite, noMatchBlocked) in CurveEdges)
        {
            Expect(counts, $"pair/weight-curve/MATCH/REVIEW/{edge}/concluded", match);
            Expect(counts, $"pair/weight-curve/MATCH/REVIEW/{edge}/opposite", matchOpposite);
            Expect(counts, $"pair/weight-curve/MATCH/REVIEW/{edge}/blocked", matchBlocked);
            Expect(counts, $"pair/weight-curve/NO_MATCH/REVIEW/{edge}/concluded", noMatch);
            Expect(counts, $"pair/weight-curve/NO_MATCH/REVIEW/{edge}/opposite", noMatchOpposite);
            Expect(counts, $"pair/weight-curve/NO_MATCH/REVIEW/{edge}/blocked", noMatchBlocked);
        }
    }
}
