using System.Globalization;

namespace Aml.MatchEval;

internal static partial class BankAgreementCheck
{
    private const string Name = "張文華", Passport = "P00123456", Birth = "1980/05/20", AsOf = "2026-05-20";
    private const string PrivateReason = "核閱範例內文", Attachment = "測試私人檔案.bin";
    private static readonly string[] BankAnswers = ["符合", "未符合"];
    private static readonly string[] MainDecisions = ["MATCH", "NO_MATCH", "REVIEW"];
    private static readonly string[] AgreementRates = ["match-agreement", "no-match-agreement"];

    internal static void Run()
    {
        var scratch = Directory.CreateTempSubdirectory("aml-bank-check-");
        var root = scratch.CreateSubdirectory("cases");
        try
        {
            SeedMainCases(root);
            var report = CaptureReport(root, Path.Combine(scratch.FullName, "counts"));
            CheckMainCounts(Parse(report));
            CheckPrivacy(root, report);
            CheckFlatWeights(scratch, root);
            CheckSingleAndEntityCases(scratch);
            CheckWeightCurveEdges();
        }
        finally
        {
            scratch.Delete(recursive: true);
        }
    }

    private static void SeedMainCases(DirectoryInfo root)
    {
        WriteCase(root, "範例甲案", [("95000101", "符合", "證號", "Male", true), ("95000102", "未符合", "性別", "Female", false)], duplicate: true);
        WriteCase(root, "範例乙案", [("95000201", "未符合", "證號", "Male", true), ("95000202", "符合", "性別", "Female", false)]);
        WriteCase(root, "範例丙案", [("95000301", "符合", "姓名", "Female", true), ("95000302", "未符合", "姓名", "Female", true)]);
        WriteCase(root, "範例丁案", [("95000401", "-", "-", "Male", true), ("95000402", "未符合", "地址", null, false)]);
        var malformed = root.CreateSubdirectory("範例壞案");
        File.WriteAllText(Path.Combine(malformed.FullName, "案件資訊.txt"), "不完整的範例內文");
        File.WriteAllText(Path.Combine(root.FullName, "客戶-背景資料.txt"), PrivateReason);
    }

    private static string CaptureReport(DirectoryInfo root, string output)
    {
        using var console = new StringWriter(CultureInfo.InvariantCulture);
        var original = Console.Out;
        try
        {
            Console.SetOut(console);
            BankAgreement.Write(new Dictionary<string, string> { ["dir"] = root.FullName, ["asOf"] = AsOf, ["out"] = output }, CancellationToken.None);
        }
        finally
        {
            Console.SetOut(original);
        }
        var report = File.ReadAllText(Path.Combine(output, "bank-agreement.tsv"));
        if (report != console.ToString() || Directory.GetFiles(output).Length != 1)
            throw new InvalidDataException("Expected the same bank counts in the single output file and on the console.");
        return report;
    }

    private static void CheckMainCounts(Dictionary<string, long> counts)
    {
        foreach (var bank in BankAnswers)
            CheckBankSlice(counts, bank);
        CheckCaseAndFileCounts(counts);
    }

    private static void CheckBankSlice(Dictionary<string, long> counts, string bank)
    {
        foreach (var decision in MainDecisions) Expect(counts, $"pair/identity/{decision}/{bank}", 1);
        Expect(counts, $"pair/identity/PROBABLE_MATCH/{bank}", 0);
        Expect(counts, $"pair/deciding-rule/DIRECT_DOCUMENT_MATCH/MATCH/{bank}", 1);
        Expect(counts, $"pair/deciding-rule/GENDER_CONFLICT/NO_MATCH/{bank}", 1);
        Expect(counts, $"pair/reason/SOURCE_QUALITY_DOWNGRADE/REVIEW/{bank}", 1);
        Expect(counts, $"pair/evidence/IdentityDocument/Exact/{bank}", 2);
        Expect(counts, $"pair/evidence/Gender/Conflict/{bank}", 2);
        Expect(counts, $"pair/weight-term/IDENTITY_DOCUMENT/AGREES/{bank}", 2);
        Expect(counts, $"pair/weight-term/GENDER/EXACT/{bank}", 1);
        Expect(counts, $"pair/score/40/{bank}", 2);
        Expect(counts, $"pair/score/0/{bank}", 1);
        if (counts.Where(c => c.Key.StartsWith("pair/weight/", StringComparison.Ordinal) && c.Key.EndsWith('/' + bank, StringComparison.Ordinal)).Sum(c => c.Value) != 3)
            throw new InvalidDataException("Bank weight bin totals differ.");
    }

    private static void CheckCaseAndFileCounts(Dictionary<string, long> counts)
    {
        Expect(counts, "pair/rate/decided/numerator", 4);
        Expect(counts, "pair/rate/decided/denominator", 6);
        foreach (var agreement in AgreementRates)
        {
            Expect(counts, $"pair/rate/{agreement}/numerator", 1);
            Expect(counts, $"pair/rate/{agreement}/denominator", 2);
        }
        Expect(counts, "pair/unlabelled/missing", 1);
        Expect(counts, "pair/bank-reason/證號/MATCH", 2);
        Expect(counts, "pair/bank-reason/性別/NO_MATCH", 2);
        Expect(counts, "pair/bank-reason/姓名/REVIEW", 2);
        Expect(counts, "case/all/HIT/符合", 2);
        Expect(counts, "case/all/REVIEW/符合", 1);
        Expect(counts, "case/all/NOT_EVALUATED/unknown", 1);
        Expect(counts, "case/official/HIT/符合", 2);
        Expect(counts, "case-by-family/official/REVIEW/符合", 1);
        Expect(counts, "candidates-per-case/2", 4);
        CheckProfileAndFindingCounts(counts);
    }

    private static void CheckProfileAndFindingCounts(Dictionary<string, long> counts)
    {
        Expect(counts, "profiles/not-evaluated", 1);
        Expect(counts, "profile-field/native-name/present", 7);
        Expect(counts, "profile-field/birth-date/absent", 7);
        Expect(counts, "profile-field/notes/absent", 7);
        Expect(counts, "source-condition/OTHER_OFFICIAL_LIST/HIT", 7);
        Expect(counts, "finding/FIELD_ABSENT/客戶名稱", 4);
        Expect(counts, "finding/UNSUPPORTED_ATTACHMENT/file", 1);
        Expect(counts, "customer-nationalities/1", 4);
        Expect(counts, "cases/read", 4);
        Expect(counts, "cases/unreadable", 1);
        Expect(counts, "cases/error/CaseInputException", 1);
        Expect(counts, "files/read", 17);
        Expect(counts, "files/skipped", 1);
        Expect(counts, "files/unreadable", 0);
    }

    private static void CheckPrivacy(DirectoryInfo root, string report)
    {
        var privateValues = Directory.EnumerateFileSystemEntries(root.FullName, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName).OfType<string>()
            .Concat(["95000101", "95000102", "95000201", "95000202", "95000301", "95000302", "95000401", "95000402",
                Name, Passport, Birth, "1980-05-20", AsOf, PrivateReason, "不完整的範例內文", root.FullName,
                "Male", "Female", "男", "護照", "Passport", "Taiwan", "Official List", "Person", "不是"]);
        if (privateValues.Any(v => report.Contains(v, StringComparison.Ordinal)))
            throw new InvalidDataException("Private input appeared in bank counts.");
    }

    private static void WriteCase(DirectoryInfo root, string folder,
        (string Id, string Bank, string Reason, string? Gender, bool PassportMatch)[] candidates, bool duplicate = false)
    {
        var dir = root.CreateSubdirectory(folder);
        var table = new List<string> { "編號\t被偵測到的名字\t資料類別", $"1\t{Name}\t客戶", "疑似符合的名單資料",
            "編號\t姓名/名稱\t名單資料編號\t全不符合\t全符合\t理由\tIs RCA?" };
        foreach (var (id, bank, reason, gender, passportMatch) in candidates)
        {
            string Row() => $"{table.Count - 3}\t{Name}\t{id}\t{bank}\t{bank}\t{(reason == "-" ? reason : reason + PrivateReason)}\t不是";
            table.Add(Row());
            if (duplicate && table.Count == 5) table.Add(Row());
            if (gender is null) continue;
            var profile = $"Profile_ID:\t{id}\n記錄類型:\tPerson\n性別:\t{gender}\n主要名稱:\nOSN\t{Name}\n類別:\n1\tOfficial List\n";
            if (passportMatch) profile += $"身分證明:\n1\tPassport\t{Passport}\tTaiwan\n";
            File.WriteAllText(Path.Combine(dir.FullName, $"名單資料_{id}.txt"), profile);
        }
        File.WriteAllText(Path.Combine(dir.FullName, "案件資訊.txt"), string.Join('\n', table));
        File.WriteAllText(Path.Combine(dir.FullName, "客戶-背景資料.txt"), $"本地名稱\n{Name}\n性別\n男\n出生日期\n{Birth}\n國籍 1\nTaiwan\n發照地\nTaiwan\n證件種類\n護照\n證件號碼\n{Passport}");
        if (duplicate) File.WriteAllText(Path.Combine(dir.FullName, Attachment), PrivateReason);
    }

    private static void Expect(Dictionary<string, long> counts, string key, long expected)
    {
        if (!counts.TryGetValue(key, out var actual) || actual != expected)
            throw new InvalidDataException($"Bank count differs: {key}.");
    }

    private static Dictionary<string, long> Parse(string report)
    {
        var lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines[0] != "measurement\tcount") throw new InvalidDataException("Invalid bank count header.");
        return lines.Skip(1).Select(s => s.Split('\t')).ToDictionary(c => c[0], c => long.Parse(c[1], CultureInfo.InvariantCulture));
    }
}
