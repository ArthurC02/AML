using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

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
        var aliases = new[] { Name(background.Field("客戶別名")) }.OfType<string>().ToList();
        var names = new[] { Name(background.Field("本地名稱")), Name(background.Field("客戶名稱")) }.OfType<string>().Concat(aliases).Distinct().ToList();
        var nationalities = background.Field("國籍 1").ReadCountries(strict: true).Concat(background.Field("國籍 2").ReadCountries(strict: true)).Distinct().ToList();
        var addresses = Addresses(export, background.Findings);
        var dob = Date(background.Field("出生日期"));
        var opened = Date(background.Field("開戶日期"));

        return new ScreenedSubject(
            SubjectRole.Customer, null, names, background.Field("性別").ReadGender(), dob, nationalities, CustomerIdentification(background),
            null, TaxId(background.Value("稅號/統一編號")), Occupation(background.Value("職業")), Dedupe(addresses, out var dup), AddressFindings(addresses, dup, background.Findings),
            PartyType: background.Value("客戶類型"))
        {
            Relatives = Relatives(export),
            Aliases = aliases,
            Title = background.Value("職位") ?? background.Value("職稱"),
            BirthPlace = background.Value("出生地點"),
            AccountOpenedOn = opened,
        };
    }

    private sealed class BackgroundFile
    {
        private readonly string[] lines;

        public BackgroundFile(string[] lines)
        {
            this.lines = lines;
            Findings = [.. MissingFieldFindings(CustomerFields.Select(f => (f, Has(f), Raw(f)))),
                .. MissingFieldFindings(OptionalCustomerFields.Where(Has).Select(f => (f, true, Raw(f))))];
        }

        public List<Finding> Findings { get; }

        public ExportField Field(string label) => new(label, Raw(label), Findings);

        private bool Has(string label) => Array.IndexOf(lines, label) >= 0;

        private string? Raw(string label)
        {
            var at = Array.IndexOf(lines, label);
            if (at < 0 || at + 1 >= lines.Length) return null;
            var next = lines[at + 1];
            return CustomerLabels.Contains(next) ? string.Empty : next;
        }

        public string? Value(string label) => Field(label).Value;
    }

    private static List<Address> Addresses(CaseExport export, List<Finding> findings) =>
        export.Contains(ContactAddressReader.FileName)
            ? CaseExport.ReadOrMalformed(ContactAddressReader.FileName, () => ContactAddressReader.Read(export.Lines(ContactAddressReader.FileName), findings))
            : [];

    private static PartyIdentification? CustomerIdentification(BackgroundFile background) =>
        background.Field("證件號碼").ReadIdentification(IdentificationType(background.Value("證件種類")), background.Field("發照地").ReadIssuingCountry(), background.Value("證件種類"));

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
