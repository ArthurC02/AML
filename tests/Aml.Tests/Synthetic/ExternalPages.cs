using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    public static IReadOnlyList<ReceivedDocument> ReceivedPages(IReadOnlyList<SyntheticCase> cases)
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = 20261126 });
        return [.. cases.Take(20).Select(g.ReceivedPage)];
    }

    private ReceivedDocument ReceivedPage(SyntheticCase c)
    {
        var (name, stranger) = (c.Subject.Names[0], NewPerson().Hant);
        SkipDraws(1);
        var url = $"https://news.example.test/articles/{r.Next(100000, 999999)}";
        SkipDraws(2);
        var document = $"<html><head><title>詐欺案進度</title></head><body><article><h1>投資詐欺案移送偵辦</h1><p>〔本報記者／臺北報導〕{name}涉嫌以投資名義詐取款項，警方約談到案後依詐欺罪嫌移送地檢署偵辦。</p><p>同案的{stranger}亦遭約談。</p></article></body></html>";
        return new(c.Id, url, document, [new(name, true, true, LegalStage.Alleged), new(stranger, false, true, LegalStage.Alleged)]);
    }

    private void SkipDraws(int count)
    {
        for (var i = 0; i < count; i++) r.Next();
    }

    public static IReadOnlyList<ReceivedDocument> ReceivedDocuments(IReadOnlyList<SyntheticCase> cases)
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = 20261127 });
        string[] variants = ["VICTIM", "WITNESS", "STRANGER_DOB_FAR", "STRANGER_DOB_NEAR", "CUSTOMER_DOB"];
        var customers = FullyDescribed(cases).Take(4 * variants.Length).ToList();
        return
        [
            .. ReceivedPages(cases),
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
        var shift = variant switch { "STRANGER_DOB_FAR" => Sign() * r.Next(3, 16), "STRANGER_DOB_NEAR" => Sign(), _ => 0 };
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
        return new(c.Id, $"https://news.example.test/variants/{r.Next(100000, 999999)}", document, persons);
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
            "AGE_STRANGER_NEAR" => Sign() * r.Next(1, 3),
            "AGE_STRANGER_FAR" => Sign() * r.Next(3, 16),
            _ => P(a.StatedAgeOffByOne) ? Sign() : 0,
        };
        var (meta, line) = PublishedOn(on);
        var document = $"<html><head><title>詐欺案進度</title>{meta}</head><body><article><h1>詐欺案追蹤</h1>{line}<p>〔本報記者／高雄報導〕被告{name}（{age}歲）涉嫌詐欺，遭高雄地檢署提起公訴。</p></article></body></html>";
        return new(c.Id, $"https://news.example.test/ages/{r.Next(100000, 999999)}", document,
            [new(name, variant == "AGE_CUSTOMER", true, LegalStage.Indicted)], (meta, line) == ("", "") ? null : published);
    }

    private (string Meta, string Line) PublishedOn(DateOnly on)
    {
        var where = r.NextDouble();
        if (where < a.PagePublishedInMetadata) return ($"<meta property=\"article:published_time\" content=\"{on.Year}-{on.Month:D2}-{on.Day:D2}T09:00:00+08:00\">", "");
        if (where >= a.PagePublishedInMetadata + a.PagePublishedInText) return ("", "");
        var written = P(0.5) ? $"{on.Year}/{on.Month:D2}/{on.Day:D2} 09:00" : $"民國{on.Year - 1911}年{on.Month}月{on.Day}日";
        return ("", $"<p>{written}</p>");
    }
}
