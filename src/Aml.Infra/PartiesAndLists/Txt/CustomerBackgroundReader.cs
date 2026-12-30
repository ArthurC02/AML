using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.SubjectFields;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static partial class CustomerBackgroundReader
{
    internal const string FileName = "客戶-背景資料.txt";

    private static readonly string[] CustomerFields = ["本地名稱", "客戶名稱", FieldLabels.Gender, FieldLabels.SubjectBirthDate, "國籍 1", FieldLabels.IdentificationNumber];

    private static readonly HashSet<string> CustomerLabels =
    [
        "基本資料", "詳細資料", "客戶號碼", "客戶別名", "性別", "年收入", "稅號/統一編號", "客戶名稱", "出生日期", "證件種類", "國籍 1",
        "發照地", "本地名稱", "出生地點", "證件號碼", "國籍 2", "客戶類型", "職業", "職位", "職稱", "開戶日期",
    ];

    private static readonly string[] OptionalCustomerFields = ["客戶別名", "國籍 2", "證件種類", "發照地"];

    private const int MinTaxIdLength = 8;

    internal static ScreenedSubject Read(string[] lines, (List<Address> Addresses, List<Finding> Findings) contact, List<Relative>? relatives)
    {
        var background = new BackgroundFile([.. lines.Select(l => l.Trim())]);
        var alias = Name(background.Field("客戶別名"));
        var names = new[] { Name(background.Field("本地名稱")), Name(background.Field("客戶名稱")), alias }.OfType<string>().Distinct().ToList();
        var nationalities = background.Field("國籍 1").ReadCountries(strict: true).Concat(background.Field("國籍 2").ReadCountries(strict: true)).Distinct().ToList();
        background.Findings.AddRange(contact.Findings);
        var dob = Date(background.Field(FieldLabels.SubjectBirthDate));
        var opened = Date(background.Field("開戶日期"));

        return new ScreenedSubject(
            SubjectRole.Customer, null, names, background.Field(FieldLabels.Gender).ReadGender(), dob, nationalities, Identification(background.Field),
            null, background.Value("稅號/統一編號") is { Length: >= MinTaxIdLength } taxId ? taxId : null, Occupation(background.Value("職業")), Dedupe(contact.Addresses, out var dup), AddressFindings(contact.Addresses, dup, background.Findings),
            PartyType: background.Value("客戶類型"))
        {
            Relatives = relatives,
            Title = background.Value("職位") ?? background.Value("職稱"),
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

    private static string? Occupation(string? raw) => raw is null ? null : TrailingCode().Replace(raw, "");

    [GeneratedRegex("\\(\\d+\\)$")]
    private static partial Regex TrailingCode();
}
