using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.Cases.Txt;

/// <summary>The customer as subject: the background file 客戶-背景資料.txt, with the addresses and relatives the customer's other files give.</summary>
internal static partial class CustomerBackgroundReader
{
    internal const string FileName = "客戶-背景資料.txt";

    private const string Malformed = "MALFORMED";

    private static readonly string[] CustomerFields = ["本地名稱", "客戶名稱", "性別", "出生日期", "國籍 1", "證件號碼"];

    private static readonly HashSet<string> CustomerLabels =
    [
        "基本資料", "詳細資料", "客戶號碼", "客戶別名", "性別", "年收入", "稅號/統一編號", "客戶名稱", "出生日期", "證件種類", "國籍 1",
        "發照地", "本地名稱", "出生地點", "證件號碼", "國籍 2", "客戶類型", "職業", "職位", "職稱", "開戶日期",
    ];

    private static readonly string[] OptionalCustomerFields = ["客戶別名", "國籍 2", "證件種類", "發照地"];

    private const int MinTaxIdLength = 8;

    // Customer files: label line followed by value line; a blank value shows as the next label.
    internal static ScreenedSubject Read(CaseExport export)
    {
        var background = export.Lines(FileName).Select(l => l.Trim()).ToArray();
        string? RawValue(string label)
        {
            var at = Array.IndexOf(background, label);
            if (at < 0 || at + 1 >= background.Length) return null;
            var next = background[at + 1];
            return CustomerLabels.Contains(next) ? string.Empty : next;
        }
        string? Value(string label) => SourceValues.NullIfPlaceholder(RawValue(label));

        var findings = MissingFieldFindings(CustomerFields.Select(f => (f, Array.IndexOf(background, f) >= 0, RawValue(f)))).ToList();
        findings.AddRange(MissingFieldFindings(OptionalCustomerFields
            .Where(f => Array.IndexOf(background, f) >= 0).Select(f => (f, true, RawValue(f)))));
        // 客戶別名 is a name form of the customer, compared with the Profile's names like the others; "-" is no alias.
        var aliases = new[] { Name("客戶別名", Value("客戶別名"), findings) }.OfType<string>().ToList();
        var names = new[] { Name("本地名稱", Value("本地名稱"), findings), Name("客戶名稱", Value("客戶名稱"), findings) }.OfType<string>().Concat(aliases).Distinct().ToList();
        var nationalities = ReadCountries("國籍 1", RawValue("國籍 1"), findings, strict: true)
            .Concat(ReadCountries("國籍 2", RawValue("國籍 2"), findings, strict: true)).Distinct().ToList();
        var taxId = TaxId(Value("稅號/統一編號"));

        var addresses = export.Contains(ContactAddressReader.FileName)
            ? CaseExport.ReadOrMalformed(ContactAddressReader.FileName, () => ContactAddressReader.Read(export.Lines(ContactAddressReader.FileName), findings))
            : [];

        var dob = Date("出生日期", Value("出生日期"), findings);
        var opened = Date("開戶日期", Value("開戶日期"), findings);

        return new ScreenedSubject(
            SubjectRole.Customer, null, names, ReadGender(RawValue("性別"), findings), dob,
            nationalities, ReadDocument(DocumentType(Value("證件種類")), RawValue("證件號碼"), RawValue("發照地"), "發照地", findings, Value("證件種類")),
            null, taxId, Occupation(Value("職業")), Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: Value("客戶類型"))
        {
            Relatives = export.Contains(RelatedPartyReader.FileName)
                ? CaseExport.ReadOrMalformed(RelatedPartyReader.FileName, () => RelatedPartyReader.RelatedPeople(export.Lines(RelatedPartyReader.FileName)))
                : null,
            Aliases = aliases,
            Title = Value("職位") ?? Value("職稱"),
            BirthPlace = Value("出生地點"),
            AccountOpenedOn = opened,
        };
    }

    private static FieldValue? TaxId(string? value) => value switch
    {
        null => null,
        var t when t.Length < MinTaxIdLength => new FieldValue(t, ValueState.Ambiguous, Malformed),
        var t => new FieldValue(t, ValueState.Present),
    };

    private static string? Occupation(string? raw) => raw is null ? null : TrailingCode().Replace(raw, "");

    [GeneratedRegex("\\(\\d+\\)$")]
    private static partial Regex TrailingCode();
}
