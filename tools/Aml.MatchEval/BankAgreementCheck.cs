using System.Globalization;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.MatchEval;

internal static class BankAgreementCheck
{
    private const string Name = "張文華", Passport = "P00123456", Birth = "1980/05/20", AsOf = "2026-05-20";
    private const string PrivateReason = "核閱範例內文", Attachment = "測試私人檔案.bin";

    internal static void Run()
    {
        var scratch = Directory.CreateTempSubdirectory("aml-bank-check-");
        var root = scratch.CreateSubdirectory("cases");
        try
        {
            // Each labelled decision occurs once against each bank answer. An agreeing passport holds a gender conflict at REVIEW.
            WriteCase("範例甲案", [("95000101", "符合", "證號", "Male", true), ("95000102", "未符合", "性別", "Female", false)], duplicate: true);
            WriteCase("範例乙案", [("95000201", "未符合", "證號", "Male", true), ("95000202", "符合", "性別", "Female", false)]);
            WriteCase("範例丙案", [("95000301", "符合", "姓名", "Female", true), ("95000302", "未符合", "姓名", "Female", true)]);
            WriteCase("範例丁案", [("95000401", "-", "-", "Male", true), ("95000402", "未符合", "地址", null, false)]);
            var malformed = root.CreateSubdirectory("範例壞案");
            File.WriteAllText(Path.Combine(malformed.FullName, "案件資訊.txt"), "不完整的範例內文");
            File.WriteAllText(Path.Combine(root.FullName, "客戶-背景資料.txt"), PrivateReason);
            var output = Path.Combine(scratch.FullName, "counts");
            using var console = new StringWriter(CultureInfo.InvariantCulture);
            var original = Console.Out;
            try
            {
                Console.SetOut(console);
                BankAgreement.Write(new Dictionary<string, string> { ["dir"] = root.FullName, ["asOf"] = AsOf, ["out"] = output }, CancellationToken.None);
            }
            finally { Console.SetOut(original); }
            var report = File.ReadAllText(Path.Combine(output, "bank-agreement.tsv"));
            if (report != console.ToString() || Directory.GetFiles(output).Length != 1)
                throw new InvalidDataException("Expected the same bank counts in the single output file and on the console.");
            var counts = Parse(report);
            void Expect(string key, long expected)
            {
                if (!counts.TryGetValue(key, out var actual) || actual != expected)
                    throw new InvalidDataException($"Bank count differs: {key}.");
            }

            foreach (var bank in new[] { "符合", "未符合" })
            {
                foreach (var decision in new[] { "MATCH", "NO_MATCH", "REVIEW" }) Expect($"pair/identity/{decision}/{bank}", 1);
                Expect($"pair/identity/PROBABLE_MATCH/{bank}", 0);
                Expect($"pair/deciding-rule/DIRECT_DOCUMENT_MATCH/MATCH/{bank}", 1);
                Expect($"pair/deciding-rule/GENDER_CONFLICT/NO_MATCH/{bank}", 1);
                Expect($"pair/reason/SOURCE_QUALITY_DOWNGRADE/REVIEW/{bank}", 1);
                Expect($"pair/evidence/Document/Exact/{bank}", 2);
                Expect($"pair/evidence/Gender/Conflict/{bank}", 2);
                Expect($"pair/weight-term/DOCUMENT/AGREES/{bank}", 2);
                Expect($"pair/weight-term/GENDER/EXACT/{bank}", 1);
                Expect($"pair/score/40/{bank}", 2);
                Expect($"pair/score/0/{bank}", 1);
                if (counts.Where(c => c.Key.StartsWith("pair/weight/", StringComparison.Ordinal) && c.Key.EndsWith('/' + bank, StringComparison.Ordinal)).Sum(c => c.Value) != 3)
                    throw new InvalidDataException("Bank weight bin totals differ.");
            }
            Expect("pair/rate/decided/numerator", 4);
            Expect("pair/rate/decided/denominator", 6);
            foreach (var agreement in new[] { "match-agreement", "no-match-agreement" })
            {
                Expect($"pair/rate/{agreement}/numerator", 1);
                Expect($"pair/rate/{agreement}/denominator", 2);
            }
            Expect("pair/unlabelled/missing", 1);
            Expect("pair/bank-reason/證號/MATCH", 2);
            Expect("pair/bank-reason/性別/NO_MATCH", 2);
            Expect("pair/bank-reason/姓名/REVIEW", 2);
            Expect("case/all/HIT/符合", 2);
            Expect("case/all/REVIEW/符合", 1);
            Expect("case/all/NOT_EVALUATED/unknown", 1);
            Expect("case/official/HIT/符合", 2);
            Expect("case-by-family/official/REVIEW/符合", 1);
            Expect("candidates-per-case/2", 4);
            Expect("profiles/not-evaluated", 1);
            Expect("profile-field/native-name/present", 7);
            Expect("profile-field/birth-date/absent", 7);
            Expect("profile-field/notes/absent", 7);
            Expect("source-condition/OTHER_OFFICIAL_LIST/HIT", 7);
            Expect("finding/FIELD_ABSENT/客戶名稱", 4);
            Expect("finding/UNSUPPORTED_ATTACHMENT/file", 1);
            Expect("customer-nationalities/1", 4);
            Expect("cases/read", 4);
            Expect("cases/unreadable", 1);
            Expect("cases/error/CaseInputException", 1);
            Expect("files/read", 17);
            Expect("files/skipped", 1);
            Expect("files/unreadable", 0);

            var privateValues = Directory.EnumerateFileSystemEntries(root.FullName, "*", SearchOption.AllDirectories)
                .Select(Path.GetFileName).OfType<string>()
                .Concat(["95000101", "95000102", "95000201", "95000202", "95000301", "95000302", "95000401", "95000402",
                    Name, Passport, Birth, "1980-05-20", AsOf, PrivateReason, "不完整的範例內文", root.FullName,
                    "Male", "Female", "男", "護照", "Passport", "Taiwan", "Official List", "Person", "不是"]);
            if (privateValues.Any(v => report.Contains(v, StringComparison.Ordinal)))
                throw new InvalidDataException("Private input appeared in bank counts.");

            // With all term weights zero, the direct passport match and the gender-conflict review share bin 0.
            var parameters = Path.Combine(scratch.FullName, "weights.json");
            File.WriteAllText(parameters, """{"version":"flat","noMatchAtOrBelow":null,"matchAtOrAbove":null,"levels":{}}""");
            counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = root.FullName, ["asOf"] = AsOf, ["parameters"] = parameters }, CancellationToken.None));
            foreach (var decision in new[] { "MATCH", "REVIEW" })
            {
                Expect($"pair/weight/{decision}/0/符合", 1);
                Expect($"pair/weight-guard/MATCH/{decision}/fails/0/符合", 1);
                Expect($"pair/weight-curve/MATCH/{decision}/0/blocked", 2);
            }

            var single = scratch.CreateSubdirectory("direct-single-case");
            File.WriteAllText(Path.Combine(single.FullName, "客戶-背景資料.txt"), $"本地名稱\n{Name}\n客戶名稱\nChang Wen-Hua\n性別\n男");
            counts = Parse(RunSingle());
            Expect("cases/unreadable", 1);
            Expect("cases/error/CaseInputException", 1);
            // A row holding both bank answers cannot label a pair, but it is a positive row for the whole Case.
            File.WriteAllText(Path.Combine(single.FullName, "案件資訊.txt"), $"編號\t名字\t資料類別\n1\t{Name}\t客戶\n疑似符合的名單資料\n"
                + "編號\t姓名/名稱\t名單資料編號\t全不符合\t全符合\t理由\tIs RCA?\tPEP\n"
                + $"1\t{Name}\t95000501\t未符合\t符合\t-\t不是\t否\n2\t{Name}\t95000502\t未符合\t未符合\t-\t不是\t否");
            foreach (var id in new[] { "95000501", "95000502" })
                File.WriteAllText(Path.Combine(single.FullName, $"名單資料_{id}.txt"), $"Profile_ID:\t{id}\n記錄類型:\tPerson\n性別:\tFemale\n"
                    + "主要名稱:\n1\tWenhua\tZhang\nOSN\t章文華\n類別:\n1\tPolitically Exposed Person");
            var edgeReport = RunSingle();
            if (new[] { Name, "95000501", "95000502", "章文華", "Chang Wen-Hua", "Zhang", "Wenhua", single.FullName }.Any(edgeReport.Contains))
                throw new InvalidDataException("Private input appeared in single-Case counts.");
            counts = Parse(edgeReport);
            Expect("pair/unlabelled/conflicting", 1);
            Expect("pair/identity/NO_MATCH/未符合", 1);
            // The gender gate decides first. NATIVE_NAME_CONFLICT is then only the second token in the name evidence detail.
            Expect("pair/reason/NATIVE_NAME_CONFLICT/NO_MATCH/未符合", 1);
            Expect("pair/reason/GENDER_CONFLICT/NO_MATCH/未符合", 1);
            Expect("case/pep-rca/NOT_APPLICABLE/符合", 1);
            Expect("case-by-family/pep-rca/NOT_APPLICABLE/符合", 1);

            // Here the configured weight concludes NO_MATCH, but its threshold curve starts from REVIEW.
            File.AppendAllText(Path.Combine(single.FullName, "客戶-背景資料.txt"), "\n國籍 1\nTaiwan");
            File.WriteAllText(Path.Combine(single.FullName, "名單資料_95000502.txt"), "Profile_ID:\t95000502\n記錄類型:\tPerson\n"
                + "主要名稱:\n編號\t名字\t姓\n1\tWen-ming\tChang\n國家資料:\n編號\t類型\t國家\n1\tCitizenship\tJapan");
            File.WriteAllText(parameters, """{"version":"negative","noMatchAtOrBelow":-1,"matchAtOrAbove":null,"levels":{"NAME:PARTIAL_FAR":{"m":0.125,"u":0.5},"NATIONALITY:DIFFERENT":{"m":0.125,"u":0.5}}}""");
            counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = single.FullName, ["asOf"] = AsOf, ["parameters"] = parameters }, CancellationToken.None));
            Expect("pair/deciding-rule/FS_WEIGHT_NO_MATCH/NO_MATCH/未符合", 1);
            Expect("pair/weight/REVIEW/-4/未符合", 1);
            Expect("pair/weight-guard/NO_MATCH/REVIEW/holds/-4/未符合", 1);
            Expect("pair/weight-curve/NO_MATCH/REVIEW/-4/concluded", 1);

            // Check the deciding-rule counter through the same export reader as a bank run.
            var entity = scratch.CreateSubdirectory("entity-registration");
            const string company = "範例驗證公司";
            File.WriteAllText(Path.Combine(entity.FullName, "客戶-背景資料.txt"),
                $"本地名稱\n{company}\n客戶類型\n法人\n國籍 1\nTaiwan\n稅號/統一編號\n24536817");
            File.WriteAllText(Path.Combine(entity.FullName, "案件資訊.txt"),
                $"編號\t名字\t資料類別\n1\t{company}\t客戶\n疑似符合的名單資料\n編號\t姓名/名稱\t名單資料編號\t全不符合\t全符合\t理由\tIs RCA?\n1\t{company}\t95000901\t符合\t符合\t-\t不是");
            File.WriteAllText(Path.Combine(entity.FullName, "名單資料_95000901.txt"),
                $"Profile_ID:\t95000901\n記錄類型:\tEntity\n主要名稱:\nOSN\t{company}\n身分證明:\n1\t統一編號\t24536817\tTaiwan");
            counts = Parse(BankAgreement.Run(new Dictionary<string, string> { ["dir"] = entity.FullName, ["asOf"] = AsOf }, CancellationToken.None));
            Expect($"pair/deciding-rule/{ReasonCodes.DirectEntityIdentifierMatch}/MATCH/符合", 1);

            var curve = new BankWeightCurve();
            curve.Add(IdentityDecision.Review, -1, true, true, false);
            curve.Add(IdentityDecision.Review, -0.25, false, true, true);
            curve.Add(IdentityDecision.Review, 1, true, false, true);
            curve.Add(IdentityDecision.Review, 1.75, true, true, false);
            var edgeCounts = new BankCounts();
            curve.Complete(edgeCounts);
            counts = Parse(edgeCounts.Report());
            // Exact and fractional weights land on opposite sides of the next integer for the two cuts.
            foreach (var (edge, match, matchOpposite, matchBlocked, noMatch, noMatchOpposite, noMatchBlocked) in new[] {
                (-1, 3, 2, 1, 1, 0, 0), (0, 2, 1, 0, 2, 1, 0), (1, 2, 1, 0, 2, 1, 1), (2, 0, 0, 0, 3, 1, 1) })
            {
                Expect($"pair/weight-curve/MATCH/REVIEW/{edge}/concluded", match);
                Expect($"pair/weight-curve/MATCH/REVIEW/{edge}/opposite", matchOpposite);
                Expect($"pair/weight-curve/MATCH/REVIEW/{edge}/blocked", matchBlocked);
                Expect($"pair/weight-curve/NO_MATCH/REVIEW/{edge}/concluded", noMatch);
                Expect($"pair/weight-curve/NO_MATCH/REVIEW/{edge}/opposite", noMatchOpposite);
                Expect($"pair/weight-curve/NO_MATCH/REVIEW/{edge}/blocked", noMatchBlocked);
            }

            string RunSingle() => BankAgreement.Run(new Dictionary<string, string> { ["dir"] = single.FullName, ["asOf"] = AsOf }, CancellationToken.None);
        }
        finally { scratch.Delete(recursive: true); }

        void WriteCase(string folder, (string Id, string Bank, string Reason, string? Gender, bool PassportMatch)[] candidates, bool duplicate = false)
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
                Write($"名單資料_{id}.txt", profile);
            }
            Write("案件資訊.txt", string.Join('\n', table));
            Write("客戶-背景資料.txt", $"本地名稱\n{Name}\n性別\n男\n出生日期\n{Birth}\n國籍 1\nTaiwan\n發照地\nTaiwan\n證件種類\n護照\n證件號碼\n{Passport}");
            if (duplicate) Write(Attachment, PrivateReason);
            void Write(string file, string text) => File.WriteAllText(Path.Combine(dir.FullName, file), text);
        }
    }

    private static Dictionary<string, long> Parse(string report)
    {
        var lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines[0] != "measurement\tcount") throw new InvalidDataException("Invalid bank count header.");
        return lines.Skip(1).Select(s => s.Split('\t')).ToDictionary(c => c[0], c => long.Parse(c[1], CultureInfo.InvariantCulture));
    }
}
