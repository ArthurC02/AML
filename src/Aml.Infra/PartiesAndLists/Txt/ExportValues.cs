using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Documents;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ExportValues
{
    internal const string RegistrationNumberType = "REGISTRATION_NUMBER";

    internal static string? Country(string field, string? raw, List<string> findings)
    {
        var (codes, ambiguous) = ReadCountryCell(field, raw, findings, single: true);
        return !ambiguous && codes is [var code] ? code : null;
    }

    internal static IReadOnlyList<string> ReadCountries(string field, string? raw, List<string> findings, bool strict = false) =>
        ReadCountryCell(field, raw, findings, strict: strict).Codes;

    internal static (IReadOnlyList<string> Codes, bool Ambiguous) ReadCountryCell(string field, string? raw, List<string> findings, bool single = false, bool strict = false)
    {
        var (codes, ambiguous) = SourceValues.CountryValues(raw, strict);
        ambiguous |= single && codes.Count > 1;
        if (ambiguous) findings.Add($"{Ambiguous}:{field}");
        else if (codes.Count == 0 && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{PlaceholderText}:{field}");
        return (codes, ambiguous);
    }

    internal static Gender? ReadGender(string? raw, List<string> findings)
    {
        var value = SourceValues.Gender(raw);
        if (value is null && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{Unparseable}:\u6027\u5225");
        return value;
    }

    internal static Document? ReadDocument(string? type, string? rawNumber, string? country, bool ambiguous, List<string> findings, string? written)
    {
        if (SourceValues.NullIfPlaceholder(rawNumber) is not { } number) return null;
        if (DocumentNumbers.ComparableKey(number, type) is null) findings.Add($"{Unparseable}:\u8B49\u4EF6\u865F\u78BC");
        return new Document(type, number, country) { IssuingCountryAmbiguous = ambiguous, TypeAsWritten = type == RegistrationNumberType ? written : null };
    }
}
