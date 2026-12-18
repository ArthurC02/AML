using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.Cases.Txt.SubjectFields;

namespace Aml.Infra.Cases.Txt;

/// <summary>The customer's addresses in the contact file 客戶-聯絡資料.txt.</summary>
internal static class ContactAddressReader
{
    internal const string FileName = "客戶-聯絡資料.txt";

    private static bool IsCountryHeading(string line) => line.EndsWith(CountryHeadingSuffix, StringComparison.Ordinal);

    // Contact file: a "<role>(國家)" heading, then "地址" and the address, then the block's own "國家" label and value.
    internal static List<Address> Read(string[] lines, List<string> findings)
    {
        var contact = lines.Select(l => l.Trim()).ToArray();
        return Enumerable.Range(0, Math.Max(0, contact.Length - 2))
            .Where(i => IsCountryHeading(contact[i]) && contact[i + 1] == "地址")
            .Select(i => (Heading: i, Raw: SourceValues.NullIfPlaceholder(contact[i + 2])))
            .Where(x => x.Raw is not null)
            .Select(x => MakeAddress(contact[x.Heading][..^CountryHeadingSuffix.Length], x.Raw!, BlockCountry(contact, x.Heading), findings))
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
