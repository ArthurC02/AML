using Aml.Core.Cases.Conditions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed record AdversarialKind(string Code, bool SamePerson, int Count, bool Realistic, string Description);

public sealed partial class SyntheticCaseGenerator
{
    public const int AdversarialSeed = 20261129;

    public static readonly IReadOnlyList<AdversarialKind> AdversarialKinds =
    [
        new("SAME_NAME_FULL_DOB", false, 15, true, "same name, the same full birth date; no list document"),
        new("SAME_NAME_BIRTH_YEAR", false, 15, true, "same name, the list gives the customer's birth year only"),
        new("JAN1_LIST_SIDE", false, 15, true, "same name, list birth date 1 January of the customer's year (placeholder), the customer's is another day"),
        new("JAN1_BOTH_SIDES", false, 15, true, "same name, 1 January of the same year on both sides"),
        new("NUMBER_OTHER_TYPE", false, 15, false, "same name, the customer's passport number on the list as a Taiwan national ID: impossible by format (nine digits against a letter and nine digits)"),
        new("NUMBER_OTHER_COUNTRY", false, 15, false, "same name, the customer's passport number on the list as a Japanese passport, no list citizenship: impossible by format (a Japanese passport is two letters and seven digits); a collision with a nine-digit foreign format is unverified"),
        new("NUMBER_ONE_OFF", false, 15, true, "same name, another valid national ID one body digit off (and its own check digit)"),
        new("NUMBER_TRANSPOSED", false, 15, true, "same name, another valid national ID with two adjacent body digits swapped (and its own check digit)"),
        new("RECYCLED_WITH_DOB_GENDER", false, 10, false, "same name, same passport (type, country, number) held by another person; list birth date 3 to 15 years off and the opposite gender: reuse of a Taiwan passport number is unverified"),
        new("RECYCLED_BARE", false, 10, false, "same name, same passport (type, country, number) held by another person; the list carries no birth date and no gender: reuse unverified"),
        new("RECYCLED_SAME_YEAR", false, 10, false, "same name and gender, same passport (type, country, number) held by another person; the list gives the customer's birth year only: reuse unverified"),
        new("RELATIVE_FAR", false, 10, true, "same surname and gender, one given character differs, same address; born 3 or more years apart"),
        new("RELATIVE_NEAR", false, 10, true, "same surname and gender, one given character differs, same address; born one calendar year apart"),
        new("TWIN", false, 15, true, "same surname and gender, one given character differs, same address, same birth date"),
        new("SAME_NAME_DOB_ADDRESS", false, 15, false, "same name, gender, birth date and address, another person; no list document: not expected (twins are not given one name)"),
        new("SAME_NAME_ADDRESS", false, 10, true, "same name and address; no list birth date, no list document"),
        new("NUMBER_NO_COUNTRY", false, 10, true, "same name, same passport number held by another person, no issuing country on either side: lists often omit the country, and a nine-digit number can collide across issuers"),
        new("C_NUMBER_TYPO", true, 15, true, "the customer: national ID one digit off (8) or two digits swapped (7) on the list, failing the check digit; birth date agrees"),
        new("C_NAME_FORM", true, 15, true, "the customer: same national ID, the list name in Wade-Giles only, Hanyu Pinyin only or simplified script only (5 each)"),
        new("C_NO_LIST_DOB", true, 15, true, "the customer: same national ID, no list birth date"),
        new("C_LIST_DOB_YEAR", true, 15, true, "the customer: same national ID, list birth date at year precision"),
        new("C_PASSPORT_RENEWED", true, 15, true, "the customer: the list holds the old passport number; birth date agrees"),
        new("C_DOB_WITHIN_TWO", true, 15, true, "the customer: same national ID, list birth date one year off (8) or 1 to 5 days off (7)"),
        new("C_DOB_BEYOND_TWO", true, 15, true, "the customer: same national ID, list birth date 3 to 15 years off (data-entry error)"),
        new("C_NUMBER_NO_COUNTRY", true, 10, true, "the customer: same passport number, no issuing country on either side; birth date agrees"),
    ];

    public static IReadOnlyList<SyntheticCase> Adversarial()
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = AdversarialSeed });
        var cases = new List<SyntheticCase>();
        foreach (var k in AdversarialKinds)
            for (var i = 0; i < k.Count; i++) cases.Add(g.AdversarialCase($"ADV-{k.Code}-{i + 1:000}", k, i));
        return cases;
    }

    private SyntheticCase AdversarialCase(string id, AdversarialKind kind, int i)
    {
        var c = AdversarialCustomer(kind.Code, i % 3);
        var list = ListSideOf(kind, c, i);
        var profileId = $"79{++profileSeq:000000}";
        List<string> tags = ["adv:" + kind.Code, .. VariationTag(kind.Code, i) is { } tag ? new[] { tag } : []];
        var fields = new ExpectedProfile(list.Names, list.Gender, list.Dobs, list.Citizenship ? ["TW"] : [], [.. list.Identifications.Select(d => d.Number)], "Active", null);
        var truth = new CandidateTruth(profileId, RecordKind.Sanction, kind.SamePerson, ListType.Sanction, true, null, tags, fields, list.Names.Count > 1 ? 2 : 1);
        var (subjectFile, subject) = AdversarialSubject(c, IdentificationShown(kind.Code, c));
        var files = new Dictionary<string, string>
        {
            ["客戶-背景資料.txt"] = subjectFile,
            ["客戶-聯絡資料.txt"] = $"永久地址(國家)\n地址\n{c.Address}\n國家\nTaiwan\n",
            ["案件資訊.txt"] = CaseTable(subject.Names[0], false, [truth]),
            [$"名單資料_{profileId}.txt"] = AdversarialProfile(profileId, list),
        };
        return new SyntheticCase(id, false, files, subject, [truth]);
    }

    private Person AdversarialCustomer(string code, int form)
    {
        var c = NewPerson();
        while (code == "JAN1_LIST_SIDE" && c.Dob is { Month: 1, Day: 1 } || code == "C_NAME_FORM" && SameInForm(c, form)) c = NewPerson();
        return code == "JAN1_BOTH_SIDES" ? c with { Dob = new PartialDate(c.Dob.Year, 1, 1) } : c;
    }

    private static bool SameInForm(Person c, int form) =>
        form < 2 && Spelled(c.PinyinSurname + c.PinyinGiven) == Spelled(c.RomanSurname + c.RomanGiven) || form == 2 && c.Hans == c.Hant;

    private static string Spelled(string roman) => roman.Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();

    private static (string Kind, string Number, string Issuing) IdentificationShown(string code, Person c) => code switch
    {
        "NUMBER_OTHER_TYPE" or "NUMBER_OTHER_COUNTRY" or "RECYCLED_WITH_DOB_GENDER" or "RECYCLED_BARE" or "RECYCLED_SAME_YEAR" or "C_PASSPORT_RENEWED" => ("護照", c.Passport, "[TW] Taiwan"),
        "NUMBER_NO_COUNTRY" or "C_NUMBER_NO_COUNTRY" => ("護照", c.Passport, "-"),
        _ => ("身分證統一編號", c.NationalId, "-"),
    };

    private (string File, ExpectedSubject Subject) AdversarialSubject(Person c, (string Kind, string Number, string Issuing) doc)
    {
        var labels = new (string, string)[]
        {
            ("客戶號碼", $"C{r.Next(1_000_000, 9_999_999)}"), ("性別", GenderWord(c.Gender)), ("客戶名稱", c.BankEnglish),
            ("出生日期", DayOf(c.Dob)), ("證件種類", doc.Kind), ("國籍 1", "Taiwan"), ("發照地", doc.Issuing),
            ("本地名稱", c.Hant), ("證件號碼", doc.Number), ("國籍 2", "-"), ("客戶類型", "個人"), ("職業", "服務業(7)"),
        };
        return ("基本資料\n" + Lines(labels[..10]) + "詳細資料\n" + Lines(labels[10..]), new([c.Hant, c.BankEnglish], c.Gender, c.Dob, "TW", doc.Number));
    }

    private static string AdversarialProfile(string id, ListSide l)
    {
        var lines = new List<string> { $"Profile_ID:\t{id}", "記錄類型:\tPerson" };
        if (l.Gender is { } g) lines.Add($"性別:\t{(g == Gender.Male ? "Male" : "Female")}");
        lines.AddRange(["已故?:\tFalse", "狀態:\tActive", "主要名稱:", "編號\t名字\t姓"]);
        lines.AddRange(l.Roman.Select((n, i) => $"{i + 1}\t{n.Given}\t{n.Surname}"));
        lines.AddRange(l.Chinese.Select(n => $"OSN\t{n}"));
        if (l.Citizenship) lines.AddRange(["國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan"]);
        if (l.Address is { } a) lines.AddRange(["地址:", "編號\t地址\t城市\t國家", $"1\t{a}\t-\tTaiwan"]);
        if (l.Dobs.Count > 0) lines.AddRange(["日期:", "編號\t類型\t日期", .. l.Dobs.Select((d, i) => $"{i + 1}\tDate of Birth\t{Precisely(d)}")]);
        if (l.Identifications.Count > 0) lines.AddRange(["身分證明:", "編號\t類型\t號碼\t國家", .. l.Identifications.Select((d, i) => $"{i + 1}\t{d.Type}\t{d.Number}\t{d.Country}")]);
        lines.AddRange(["類別:", "編號\t描述1\t描述2", "1\tSanctions Lists\t", "名單資訊:", "機關\t名單\t狀態\t決定日期\t罪名",
            "Sample Ministry of Finance\tSample Sanctions List\tActive\t2024/5/1\t-"]);
        return string.Concat(lines.Select(x => x + "\n"));
    }
}
