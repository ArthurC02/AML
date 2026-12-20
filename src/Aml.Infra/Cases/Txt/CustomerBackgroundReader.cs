using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists;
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

    internal static ScreenedSubject Read(CaseExport export)
    {
        var background = new BackgroundFile(export.Lines(FileName).Select(l => l.Trim()).ToArray());
        var findings = FieldFindings(background);
        // 客戶別名 is a name form of the customer, compared with the Profile's names like the others; "-" is no alias.
        var aliases = new[] { Name("客戶別名", background.Value("客戶別名"), findings) }.OfType<string>().ToList();
        var names = new[] { Name("本地名稱", background.Value("本地名稱"), findings), Name("客戶名稱", background.Value("客戶名稱"), findings) }
            .OfType<string>().Concat(aliases).Distinct().ToList();
        var nationalities = ReadCountries("國籍 1", background.Raw("國籍 1"), findings, strict: true)
            .Concat(ReadCountries("國籍 2", background.Raw("國籍 2"), findings, strict: true)).Distinct().ToList();
        var addresses = Addresses(export, findings);
        var dob = Date("出生日期", background.Value("出生日期"), findings);
        var opened = Date("開戶日期", background.Value("開戶日期"), findings);

        return new ScreenedSubject(
            SubjectRole.Customer, null, names, ReadGender(background.Raw("性別"), findings), dob, nationalities, CustomerDocument(background, findings),
            null, TaxId(background.Value("稅號/統一編號")), Occupation(background.Value("職業")), Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings),
            PartyType: background.Value("客戶類型"))
        {
            Relatives = Relatives(export),
            Aliases = aliases,
            Title = background.Value("職位") ?? background.Value("職稱"),
            BirthPlace = background.Value("出生地點"),
            AccountOpenedOn = opened,
        };
    }

    // Customer files: label line followed by value line; a blank value shows as the next label.
    private sealed class BackgroundFile(string[] lines)
    {
        public bool Has(string label) => Array.IndexOf(lines, label) >= 0;

        public string? Raw(string label)
        {
            var at = Array.IndexOf(lines, label);
            if (at < 0 || at + 1 >= lines.Length) return null;
            var next = lines[at + 1];
            return CustomerLabels.Contains(next) ? string.Empty : next;
        }

        public string? Value(string label) => SourceValues.NullIfPlaceholder(Raw(label));
    }

    private static List<string> FieldFindings(BackgroundFile background)
    {
        var findings = MissingFieldFindings(CustomerFields.Select(f => (f, background.Has(f), background.Raw(f)))).ToList();
        findings.AddRange(MissingFieldFindings(OptionalCustomerFields.Where(background.Has).Select(f => (f, true, background.Raw(f)))));
        return findings;
    }

    private static List<Address> Addresses(CaseExport export, List<string> findings) =>
        export.Contains(ContactAddressReader.FileName)
            ? CaseExport.ReadOrMalformed(ContactAddressReader.FileName, () => ContactAddressReader.Read(export.Lines(ContactAddressReader.FileName), findings))
            : [];

    private static Document? CustomerDocument(BackgroundFile background, List<string> findings) =>
        ReadDocument(DocumentType(background.Value("證件種類")), background.Raw("證件號碼"), background.Raw("發照地"), "發照地", findings, background.Value("證件種類"));

    private static List<Relative>? Relatives(CaseExport export) =>
        export.Contains(RelatedPartyReader.FileName)
            ? CaseExport.ReadOrMalformed(RelatedPartyReader.FileName, () => RelatedPartyReader.RelatedPeople(export.Lines(RelatedPartyReader.FileName)))
            : null;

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
