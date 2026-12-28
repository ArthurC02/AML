using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private static string ProfileFile(ListedProfile p, bool html)
    {
        var (scalars, tables) = (Scalars(p), Tables(p));
        if (!html)
            return string.Concat(scalars.Select(s => $"{s.Label}:\t{s.Value}\n"))
                + string.Concat(tables.Select(t => $"{t.Key}:\n{t.Header}\n" + string.Concat(t.Rows.Select(row => row + "\n"))));
        static string Row(string row, string cell) => "<tr>" + string.Concat(row.Split('\t').Select(x => $"<{cell}>{x}</{cell}>")) + "</tr>";
        return "<html><body>" + Table(scalars)
            + string.Concat(tables.Select(t => $"<h3>{t.Key}</h3><table>{Row(t.Header, "th")}{string.Concat(t.Rows.Select(row => Row(row, "td")))}</table>"))
            + "</body></html>";
    }

    private static List<(string Label, string Value)> Scalars(ListedProfile p)
    {
        var scalars = new List<(string, string)> { ("Profile_ID", p.Id), ("記錄類型", "Person") };
        if (p.Gender is { } g) scalars.Add(("性別", g == Gender.Male ? "Male" : "Female"));
        scalars.Add(("已故?", "False"));
        scalars.Add(("狀態", "Active"));
        if (!p.OnList) scalars.Add(("關鍵字", "Fraud"));
        return scalars;
    }

    private static List<(string Key, string Header, List<string> Rows)> Tables(ListedProfile p)
    {
        var tables = new List<(string Key, string Header, List<string> Rows)>
        {
            ("主要名稱", "編號\t名字\t姓", [$"1\t{p.Names.Roman.Given}\t{p.Names.Roman.Surname}", .. p.Names.Chinese.Select(n => $"OSN\t{n}")]),
            ("拼寫變化", "編號\t名字\t姓", [.. p.Names.Alias.Select(n => $"OSN\t{n}")]),
            ("國家資料", "編號\t類型\t國家", p.Citizenship.Count > 0 ? ["1\tCitizenship\tTaiwan"] : []),
            ("地址", "編號\t地址\t城市\t國家", p.Address is not null ? [$"1\t{p.Address}\t-\tTaiwan"] : []),
            ("日期", "編號\t類型\t日期", [.. p.Dobs.Select((d, i) => $"{i + 1}\tDate of Birth\t{Precisely(d)}")]),
            ("身分證明", "編號\t類型\t號碼\t國家", [.. p.Identifications.Select((d, i) => $"{i + 1}\t{d.Type}\t{d.Number}\tTaiwan")]),
            ("職位", "編號\t職位\t組織\t起始日期\t結束日期", p.Roles),
            ("關係人", "編號\tProfile_ID\t姓名\t類型\t關係", p.Relationships),
            ("類別", "編號\t描述1\t描述2", [$"1\t{p.Category.Main}\t{p.Category.Sub ?? ""}"]),
            ("名單資訊", "機關\t名單\t狀態\t決定日期\t罪名", p.Official is not null ? [p.Official] : []),
        };
        return [.. tables.Where(t => t.Rows.Count > 0)];
    }

    private static string Precisely(PartialDate d) =>
        d.Precision switch { DatePrecision.Day => $"{d.Year}/{d.Month}/{d.Day}", DatePrecision.Month => $"{d.Year}/{d.Month}", _ => $"{d.Year}" };
}
