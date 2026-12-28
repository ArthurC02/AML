using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    public static IReadOnlyList<ExternalFixture> External(IReadOnlyList<SyntheticCase> cases, int customers = 20, int seed = 20261126)
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = seed });
        var result = new List<ExternalFixture>();
        foreach (var c in cases.Take(customers))
        {
            var stranger = g.NewPerson().Hant;
            var stage = g.Pick([LegalStage.Alleged, LegalStage.Indicted, LegalStage.Convicted]);
            result.Add(g.ReceivedPage(c, stranger));
            result.Add(g.MaskedJudgment(c, stage));
            result.AddRange(SearchResults(c));
        }
        return result;
    }

    private ExternalFixture ReceivedPage(SyntheticCase c, string stranger)
    {
        var name = c.Subject.Names[0];
        var document = $"<html><head><title>詐欺案進度</title></head><body><article><h1>投資詐欺案移送偵辦</h1><p>〔本報記者／臺北報導〕{name}涉嫌以投資名義詐取款項，警方約談到案後依詐欺罪嫌移送地檢署偵辦。</p><p>同案的{stranger}亦遭約談。</p></article></body></html>";
        return new("RECEIVED_URL", c.Id, "NEWS", $"https://news.example.test/articles/{r.Next(100000, 999999)}", document,
            [(name, true, LegalStage.Alleged), (stranger, false, LegalStage.Alleged)]);
    }

    private ExternalFixture MaskedJudgment(SyntheticCase c, LegalStage stage)
    {
        var name = c.Subject.Names[0];
        var masked = name[0] + "○" + name[2..];
        var verdict = stage == LegalStage.Convicted ? $"{masked}犯詐欺取財罪，處有期徒刑一年。" : $"{masked}無罪。";
        var judgment = $"臺灣臺北地方法院刑事判決\n114年度易字第{r.Next(100, 999)}號\n公訴人 臺灣臺北地方檢察署檢察官\n被告 {masked} 男 民國70年1月1日生\n住臺北市○○區○○路○號\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n{verdict}\n";
        return new("PERIODIC_JUDGMENT", c.Id, "JUDGMENT", $"https://judgment.example.test/JY/{r.Next(100000, 999999)}", judgment,
            [(masked, false, stage == LegalStage.Convicted ? LegalStage.Convicted : LegalStage.Acquitted)]);
    }

    private static ExternalFixture[] SearchResults(SyntheticCase c)
    {
        var name = c.Subject.Names[0];
        return
        [
            new("GROUNDING_SEARCH", c.Id, "SEARCH_RESULT", $"https://news.example.test/search/{c.Id}/1",
                $"{name}涉詐欺遭起訴 | 範例日報", [(name, true, LegalStage.Indicted)]),
            new("GROUNDING_SEARCH", c.Id, "SEARCH_RESULT", $"https://news.example.test/search/{c.Id}/2",
                $"同名不同人：{name}（另一位）獲頒服務獎 | 示範新聞網", [(name, false, LegalStage.Unknown)]),
            new("GROUNDING_SEARCH", c.Id, "SEARCH_RESULT", $"https://news.example.test/search/{c.Id}/3",
                "地方新聞：社區活動報導 | 示範新聞網", []),
        ];
    }

    public static IReadOnlyList<ReceivedDocument> ReceivedDocuments(IReadOnlyList<SyntheticCase> cases)
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = 20261127 });
        string[] variants = ["VICTIM", "WITNESS", "STRANGER_DOB_FAR", "STRANGER_DOB_NEAR", "CUSTOMER_DOB"];
        var customers = FullyDescribed(cases).Take(4 * variants.Length).ToList();
        return
        [
            .. External(cases).Where(f => f.Scenario == "RECEIVED_URL")
                .Select(f => new ReceivedDocument(f.CustomerCase, "CUSTOMER_AND_CO_NAMED", f.Url, f.Content, [.. f.Persons.Select(p => new DocumentPersonTruth(p.WrittenName, p.IsCustomer, true, p.Stage))])),
            .. customers.Select((c, i) => g.VariantDocument(c, variants[i % variants.Length])),
            .. AgeDocuments(customers.Count, cases),
        ];
    }

    private static IEnumerable<SyntheticCase> FullyDescribed(IReadOnlyList<SyntheticCase> cases) =>
        cases.Skip(20).Where(c => c.Subject is { Dob.Precision: DatePrecision.Day, Gender: not null } && c.Subject.Names[0].Length == 3);

    private ReceivedDocument VariantDocument(SyntheticCase c, string variant)
    {
        var (name, dob, sex) = (c.Subject.Names[0], c.Subject.Dob!.Value, GenderWord(c.Subject.Gender));
        var other = NewPerson().Hant;
        var shift = variant switch { "STRANGER_DOB_FAR" => (P(0.5) ? 1 : -1) * r.Next(3, 16), "STRANGER_DOB_NEAR" => P(0.5) ? 1 : -1, _ => 0 };
        var stated = shift == 0 ? dob : new PartialDate(dob.Year + shift, dob.Month, Math.Min(dob.Day!.Value, 28));
        var roc = $"民國{stated.Year - 1911}年{stated.Month}月{stated.Day}日生";
        var (lead, persons) = variant switch
        {
            "VICTIM" => ($"〔本報記者／臺北報導〕{other}涉嫌以投資名義詐取款項，被害人{name}報案後，警方約談到案依詐欺罪嫌移送地檢署偵辦。",
                new DocumentPersonTruth[] { new(other, false, true, LegalStage.Alleged), new(name, true, false, LegalStage.Unknown) }),
            "WITNESS" => ($"〔本報記者／臺中報導〕{other}涉嫌詐欺，遭臺中地檢署提起公訴，證人{name}出庭作證。",
                [new(other, false, true, LegalStage.Indicted), new(name, true, false, LegalStage.Unknown)]),
            _ => ($"〔本報記者／高雄報導〕被告{name}（{sex}，{roc}）涉嫌詐欺，遭高雄地檢署提起公訴。", [new(name, variant == "CUSTOMER_DOB", true, LegalStage.Indicted)]),
        };
        var document = $"<html><head><title>詐欺案進度</title></head><body><article><h1>詐欺案追蹤</h1><p>{lead}</p></article></body></html>";
        return new(c.Id, variant, $"https://news.example.test/variants/{r.Next(100000, 999999)}", document, persons);
    }

    private static IEnumerable<ReceivedDocument> AgeDocuments(int skip, IReadOnlyList<SyntheticCase> cases)
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = 20261128 });
        string[] variants = ["AGE_CUSTOMER", "AGE_STRANGER_NEAR", "AGE_STRANGER_FAR"];
        return FullyDescribed(cases).Skip(skip).Take(8 * variants.Length).Select((c, i) => g.AgeDocument(c, variants[i % variants.Length]));
    }

    private ReceivedDocument AgeDocument(SyntheticCase c, string variant)
    {
        var name = c.Subject.Names[0];
        var on = a.AsOf.AddDays(-r.Next(1, 3 * 365));
        var published = new PartialDate(on.Year, on.Month, on.Day);
        var age = AgeAt(c.Subject.Dob!.Value, published);
        age += variant switch
        {
            "AGE_STRANGER_NEAR" => (P(0.5) ? 1 : -1) * r.Next(1, 3),
            "AGE_STRANGER_FAR" => (P(0.5) ? 1 : -1) * r.Next(3, 16),
            _ => P(a.StatedAgeOffByOne) ? (P(0.5) ? 1 : -1) : 0,
        };
        var (meta, line) = PublishedOn(on);
        var document = $"<html><head><title>詐欺案進度</title>{meta}</head><body><article><h1>詐欺案追蹤</h1>{line}<p>〔本報記者／高雄報導〕被告{name}（{age}歲）涉嫌詐欺，遭高雄地檢署提起公訴。</p></article></body></html>";
        return new(c.Id, variant, $"https://news.example.test/ages/{r.Next(100000, 999999)}", document,
            [new(name, variant == "AGE_CUSTOMER", true, LegalStage.Indicted)], (meta, line) == ("", "") ? null : published);
    }

    private (string Meta, string Line) PublishedOn(DateOnly on)
    {
        var where = r.NextDouble();
        if (where < a.PagePublishedInMetadata) return ($"<meta property=\"article:published_time\" content=\"{on.Year}-{on.Month:D2}-{on.Day:D2}T09:00:00+08:00\">", "");
        if (where >= a.PagePublishedInMetadata + a.PagePublishedInText) return ("", "");
        return ("", $"<p>{(P(0.5) ? $"{on.Year}/{on.Month:D2}/{on.Day:D2} 09:00" : $"民國{on.Year - 1911}年{on.Month}月{on.Day}日")}</p>");
    }
}
