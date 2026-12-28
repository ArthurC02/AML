using System.Text;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private const string RelatedPartyRef = "R0000001";

    private readonly SyntheticAssumptions a;
    private readonly Random r;
    private int profileSeq;

    private SyntheticCaseGenerator(SyntheticAssumptions assumptions)
    {
        a = assumptions;
        r = new Random(assumptions.Seed);
    }

    public static IReadOnlyList<SyntheticCase> Generate(SyntheticAssumptions? assumptions = null)
    {
        var g = new SyntheticCaseGenerator(assumptions ?? SyntheticAssumptions.Default);
        var cases = new List<SyntheticCase>();
        foreach (var (kind, n) in g.a.Cases)
            for (var i = 0; i < n; i++) cases.Add(g.Case($"SYN-{kind}-{i + 1:000}", kind));
        return cases;
    }

    public static string Digest(IReadOnlyList<SyntheticCase> cases)
    {
        var sb = new StringBuilder();
        foreach (var c in cases)
            foreach (var (name, text) in c.Files.OrderBy(f => f.Key, StringComparer.Ordinal))
                sb.Append(c.Id).Append('/').Append(name).Append('\n').Append(text);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    private SyntheticCase Case(string id, RecordKind kind)
    {
        var customer = NewPerson();
        var html = P(a.Html);
        var relatedParty = kind == RecordKind.Rca && P(a.RcaRelatedParty);
        var candidates = new List<(CandidateTruth Truth, string File, string? News)>();
        var same = P(a.SamePerson);
        candidates.Add(Candidate(customer, new(kind, same ? customer : Stranger(customer), same, []), html));
        if (P(a.SecondStrangerProfile))
            candidates.Add(Candidate(customer, new(kind, Stranger(customer), false, []), html));

        var extension = html ? ".html" : ".txt";
        var (subjectFile, subject) = SubjectFile(customer, relatedParty, html);
        var files = new Dictionary<string, string> { [(relatedParty ? "客戶-關聯人背景資料" : "客戶-背景資料") + extension] = subjectFile };
        if (!relatedParty) files["客戶-聯絡資料.txt"] = $"永久地址(國家)\n地址\n{customer.Address}\n國家\nTaiwan\n";
        files["案件資訊.txt"] = CaseTable(subject.Names[0], relatedParty, candidates.Select(c => c.Truth).ToList());
        foreach (var (truth, file, news) in candidates)
        {
            files[$"名單資料_{truth.ProfileId}{extension}"] = file;
            if (news is not null) files[$"新聞資訊_{truth.ProfileId}.txt"] = news;
        }
        return new SyntheticCase(id, html, files, subject, candidates.Select(c => c.Truth).ToList());
    }

    private (string File, ExpectedSubject Subject) SubjectFile(Person c, bool relatedParty, bool html)
    {
        var gender = P(a.CustomerGenderMissing) ? null : (Gender?)c.Gender;
        var dob = P(a.CustomerDobMissing) ? null : (PartialDate?)c.Dob;
        var passport = P(a.CustomerPassport);
        var held = passport ? c.Passport : c.NationalId;
        var doc = P(a.CustomerIdentificationMissing) ? null : held;
        var subject = new ExpectedSubject(relatedParty ? [c.Hant] : [c.Hant, c.BankEnglish], gender, dob, "TW", doc);
        return (relatedParty ? RelatedPartyFile(subject, passport, html) : CustomerFile(subject, passport, html), subject);
    }

    private static string RelatedPartyFile(ExpectedSubject s, bool passport, bool html)
    {
        var fields = new (string, string)[]
        {
            ("參考號碼", RelatedPartyRef), ("姓名/名稱", s.Names[0]), ("性別", GenderWord(s.Gender)), ("出生日期", DayOf(s.Dob)), ("國籍", "Taiwan"),
            ("證件種類", passport ? "護照" : "身分證統一編號"), ("證件號碼", s.IdentificationNumber ?? "-"), ("類型", "個人"),
        };
        return html ? Table(fields) : string.Concat(fields.Select(f => $"{f.Item1} ：\n{f.Item2}\n"));
    }

    private string CustomerFile(ExpectedSubject s, bool passport, bool html)
    {
        var labels = new (string, string)[]
        {
            ("客戶號碼", $"C{r.Next(1_000_000, 9_999_999)}"), ("性別", GenderWord(s.Gender)), ("客戶名稱", s.Names[1]), ("出生日期", DayOf(s.Dob)),
            ("證件種類", passport ? "護照" : "身分證統一編號"), ("國籍 1", "Taiwan"), ("發照地", passport ? "[TW] Taiwan" : "-"),
            ("本地名稱", s.Names[0]), ("證件號碼", s.IdentificationNumber ?? "-"), ("國籍 2", "-"), ("客戶類型", "個人"), ("職業", "服務業(7)"),
        };
        return html
            ? "<html><body><h2>基本資料</h2>" + Table(labels[..10]) + "<h2>詳細資料</h2>" + Table(labels[10..]) + "</body></html>"
            : "基本資料\n" + Lines(labels[..10]) + "詳細資料\n" + Lines(labels[10..]);
    }

    private static string GenderWord(Gender? x) => x switch { Gender.Male => "男", Gender.Female => "女", _ => "-" };

    private static string DayOf(PartialDate? d) => d is { } x ? $"{x.Year}/{x.Month}/{x.Day}" : "-";

    private static string Lines(IEnumerable<(string Label, string Value)> labels) => string.Concat(labels.Select(l => $"{l.Label}\n{l.Value}\n"));

    private static string Table(IEnumerable<(string Key, string Value)> rows) =>
        "<table>" + string.Concat(rows.Select(x => $"<tr><th>{x.Key}</th><td>{x.Value}</td></tr>")) + "</table>";

    private static string CaseTable(string subjectName, bool relatedParty, IReadOnlyList<CandidateTruth> candidates)
    {
        var sb = new StringBuilder();
        sb.Append("編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n");
        sb.Append(relatedParty ? $"1\t{subjectName}\t配偶\t{RelatedPartyRef}\t姓名/名稱\t-\n" : $"1\t{subjectName}\t客戶\t-\t客戶名稱\t-\n");
        sb.Append("\n疑似符合的名單資料\n");
        sb.Append("編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n");
        sb.Append("全不符合\t全符合\tPEP\t黑名單\t負面新聞\n");
        var n = 0;
        foreach (var c in candidates)
            for (var row = 0; row < c.CandidateRows; row++)
            {
                var flags = c.Tags.Contains("flags") ? Flags(c) : "\t\t";
                sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{++n}\t{c.Fields.Names[row % c.Fields.Names.Count]}\t{(row == 0 ? 100 : 95)}\t{(row == 0 ? "DJ PRIMARY" : "DJ ALT")}\t{c.ProfileId}\t-\t-\t-\t{(c.Kind == RecordKind.Rca ? "是" : "不是")}\t{flags}\n");
            }
        return sb.ToString();
    }

    private static string Flags(CandidateTruth c)
    {
        string F(bool yes) => yes ? "是" : "否";
        var blacklist = c.Kind is RecordKind.Sanction or RecordKind.WantedList && c.ConditionHolds;
        return $"{F(c.Kind == RecordKind.Pep)}\t{F(blacklist)}\t{F(c.Kind is RecordKind.News or RecordKind.PressRelease or RecordKind.CourtRuling)}";
    }
}
