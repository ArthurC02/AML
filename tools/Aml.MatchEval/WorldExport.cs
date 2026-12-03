using System.Globalization;
using System.Text;
using Aml.Core.Cases;
using Aml.Core.Scoring;
using Aml.Infra.Txt;

namespace Aml.MatchEval;

internal static class WorldExport
{
    private static readonly DateOnly AsOf = new(2026, 11, 26);

    internal static Dictionary<string, string> Files(WorldCase c, string list, int profileOffset = 0, bool addressCountry = false)
    {
        if (c.Profiles.Length == 0 || c.Profiles.Length != c.Truth.Length)
            throw new InvalidDataException("Expected one truth value per Profile.");
        var customer = c.Customer;
        if (customer.Names.Length > 3 || customer.Countries.Length > 2 || customer.Dobs.Length > 1)
            throw new InvalidDataException("Customer fields exceed the bank export layout.");
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["客戶-背景資料.txt"] = BankRecord(customer)
        };
        if (customer.Address is { } address)
            files.Add("客戶-聯絡資料.txt", $"永久地址(國家)\n地址\n{address}\n");
        var table = new StringBuilder("編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n");
        table.Append(CultureInfo.InvariantCulture, $"1\t{customer.Names.FirstOrDefault()}\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n");
        table.Append("編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n全不符合\t全符合\tPEP\t黑名單\t負面新聞\n");
        for (int i = 0; i < c.Profiles.Length; i++)
        {
            var id = (profileOffset + i + 1).ToString("D6", CultureInfo.InvariantCulture);
            var profile = c.Profiles[i];
            var name = profile.Names.FirstOrDefault() ?? "-";
            table.Append(CultureInfo.InvariantCulture, $"{i + 1}\t{name}\t-\tDJ PRIMARY\t{id}\t-\t-\t-\t{(list == "RCA" ? "是" : "不是")}\t-\t-\t-\n");
            files.Add($"名單資料_{id}.txt", ProfileRecord(profile, id, list, addressCountry));
            if (list is "Court" or "News")
            {
                var title = list == "Court" ? "刑事判決" : "案件報導";
                var publisher = list == "Court" ? "合成地方法院" : "合成日報";
                files.Add($"新聞資訊_{id}.txt", $"名單資料編號：{id}\n社會\n{title}\n編輯部\n2025 年 11 月 1 日\n{publisher}\n{profile.Narrative ?? name}\n");
            }
        }
        files.Add("案件資訊.txt", table.ToString());
        return files;
    }

    internal static bool HasTaiwanAddress(bool enabled, string? address) =>
        enabled && address != null && Aml.Core.Normalization.TaiwanAddresses.Key(address) != null;

    private static string BankRecord(WorldFields f)
    {
        var doc = f.DocType switch { "National ID" => "身分證統一編號", "Passport" => "護照", "Resident Certificate" => "居留證", _ => f.DocType };
        var gender = f.Gender switch { "Male" => "男", "Female" => "女", _ => f.Gender };
        var fields = new (string Key, string? Value)[]
        {
            ("本地名稱", f.Names.ElementAtOrDefault(0)), ("客戶名稱", f.Names.ElementAtOrDefault(1)),
            ("客戶別名", f.Names.ElementAtOrDefault(2)), ("性別", gender), ("出生日期", f.Dobs.FirstOrDefault()),
            ("國籍 1", f.Countries.ElementAtOrDefault(0)), ("國籍 2", f.Countries.ElementAtOrDefault(1)),
            ("證件種類", doc), ("證件號碼", f.DocNumber), ("發照地", f.DocCountry), ("職稱", f.Title),
            ("客戶類型", f.Entity ? "法人" : "個人"), ("雇主", f.Employer), ("死亡日期", f.Death),
            ("開戶日期", f.Death is null ? null : "2026/11/26"), ("備註", f.Narrative)
        };
        return "基本資料\n" + string.Concat(fields.Select(x => $"{x.Key}\n{x.Value ?? "-"}\n"));
    }

    private static string ProfileRecord(WorldFields f, string id, string list, bool addressCountry)
    {
        var category = list switch
        {
            "Sanction" => "Sanctions Lists",
            "PEP" => "Politically Exposed Person (PEP)",
            "RCA" => "Relative or Close Associate (RCA)",
            "News" or "Court" => "Special Interest Person (SIP)",
            _ => throw new InvalidDataException("Unknown world list type.")
        };
        var rows = new List<string>
        {
            $"Profile_ID:\t{id}", $"記錄類型:\t{(f.Entity ? "Entity" : "Person")}", "狀態:\tActive",
            "類別:", "編號\t描述1\t描述2", $"1\t{category}\t-",
            "主要名稱:", "編號\t名字\t姓", $"OSN\t{f.Names.FirstOrDefault() ?? "-"}"
        };
        if (f.Names.Length > 1)
        {
            rows.AddRange(["拼寫變化:", "編號\t名字\t姓"]);
            rows.AddRange(f.Names.Skip(1).Select(name => $"OSN\t{name}"));
        }
        if (f.Gender is { } gender) rows.Add($"性別:\t{gender}");
        if (f.Death is not null) rows.Add("已故?:\tTrue");
        if (f.Dobs.Length != 0 || f.Death is not null)
        {
            rows.AddRange(["日期:", "編號\t類型\t日期"]);
            rows.AddRange(f.Dobs.Select((dob, i) => FormattableString.Invariant($"{i + 1}\tDate of Birth\t{dob}")));
            if (f.Death is { } death) rows.Add(FormattableString.Invariant($"{f.Dobs.Length + 1}\tDate of Death\t{death}"));
        }
        if (f.Countries.Length != 0)
        {
            rows.AddRange(["國家資料:", "編號\t類型\t國家"]);
            rows.AddRange(f.Countries.Select((country, i) => FormattableString.Invariant($"{i + 1}\tCitizenship\t{country}")));
        }
        if (f.DocNumber is not null || f.DocType is not null)
            rows.AddRange(["身分證明:", "編號\t類型\t號碼\t國家", $"1\t{f.DocType ?? "-"}\t{f.DocNumber ?? "-"}\t{f.DocCountry ?? "-"}"]);
        if (f.Address is { } address)
            rows.AddRange(["地址:", "編號\t地址\t城市\t國家", $"1\t{address}\t-\t{(HasTaiwanAddress(addressCountry, address) ? "Taiwan" : "-")}"]);
        if (f.Employer is not null || f.Title is not null)
            rows.AddRange(["職位:", "編號\t職位\t組織\t起始日期\t結束日期", $"1\t{f.Title ?? "-"}\t{f.Employer ?? "-"}\t-\t-"]);
        if (list == "Sanction")
            rows.AddRange(["名單資訊:", "機關\t名單\t狀態\t決定日期\t罪名", "合成機關\t合成制裁名單\tActive\t2025/11/01\t-"]);
        if (list is not ("News" or "Court") && f.Narrative is { } narrative)
            rows.Add($"Watchlist ProfileNotes: Profile: {narrative}");
        return string.Join('\n', rows) + "\n";
    }

    internal static Observation[] Evaluate(Dictionary<string, string> files)
    {
        var input = TxtCaseReader.ReadFiles(files);
        var analysis = CaseAnalyzer.Analyze(input, asOf: AsOf);
        if (analysis.NotEvaluatedProfiles.Count > 0 || analysis.Hits.Count != input.Profiles.Count ||
            input.Profiles.Count != files.Keys.Count(k => k.StartsWith("名單資料_", StringComparison.Ordinal)))
            throw new InvalidDataException("Incomplete synthetic Case.");
        // Sequential zero-padded file IDs recover construction order independently of the product's hit order.
        return analysis.Hits.OrderBy(h => h.Profile.ProfileKey, StringComparer.Ordinal).Select(hit =>
        {
            var key = hit.Profile.ProfileKey;
            var id = Aml.Core.Retrieval.ProfileKeys.IdOf(key);
            var textSource = input.NewsByProfileId.TryGetValue(id, out var items) && items.Any(n => n.Publisher == "合成地方法院")
                ? SourceKind.CourtJudgment : SourceKind.AllowlistedNews;
            var score = ScoringRule.Identity(hit.Identity, !string.Equals(hit.Profile.RecordType, "Person", StringComparison.OrdinalIgnoreCase),
                ScoringPolicy.Proposed, text: textSource);
            return Decide.Observe(hit, null, score.Total);
        }).ToArray();
    }
}
