using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

internal static class ContactAddressReader
{
    internal const string FileName = "客戶-聯絡資料.txt";

    private static bool IsCountryHeading(string line) => line.EndsWith(CountryHeadingSuffix, StringComparison.Ordinal);

    internal static List<Address> Read(string[] lines, List<Finding> findings)
    {
        var contact = lines.Select(l => l.Trim()).ToArray();
        var blocks = Enumerable.Range(0, Math.Max(0, contact.Length - 2))
            .Where(i => IsCountryHeading(contact[i]) && contact[i + 1] == "地址")
            .Select(i => (Heading: i, Role: contact[i][..^CountryHeadingSuffix.Length], Raw: contact[i + 2] == "國家" ? "" : contact[i + 2]))
            .ToList();
        findings.AddRange(MissingFieldFindings(blocks.Where(b => b.Raw.Length == 0).Select(b => (b.Role, true, (string?)b.Raw))));
        return blocks
            .Where(b => SourceValues.NullIfPlaceholder(b.Raw) is not null)
            .Select(b => MakeAddress(b.Role, b.Raw, new ExportField(contact[b.Heading], BlockCountry(contact, b.Heading), findings)))
            .ToList();
    }

    private static string? BlockCountry(string[] contact, int heading)
    {
        var nextHeading = Array.FindIndex(contact, heading + 1, IsCountryHeading);
        var blockEnd = nextHeading < 0 ? contact.Length : nextHeading;
        var afterAddress = heading + 3;
        var countryLabel = Array.FindIndex(contact, afterAddress, blockEnd - afterAddress, l => l == "國家");
        return countryLabel >= 0 && countryLabel + 1 < contact.Length ? SourceValues.NullIfPlaceholder(contact[countryLabel + 1]) : null;
    }
}
