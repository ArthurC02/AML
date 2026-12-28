using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal readonly record struct IssuingCountry(CountryCode? Code, bool Ambiguous);

internal readonly record struct ExportField(string Name, string? Raw, List<Finding> Findings)
{
    internal const string RegistrationNumberType = "REGISTRATION_NUMBER";

    internal string? Value => SourceValues.NullIfPlaceholder(Raw);

    internal void Find(string code) => Findings.Add(Finding.Of(code, Name));

    internal CountryCode? ReadCountry() => SingleCountry(strict: false).Code;

    internal IssuingCountry ReadIssuingCountry() => SingleCountry(strict: true);

    internal IReadOnlyList<string> ReadCountries(bool strict = false) => [.. ReadCountryCell(single: false, strict).Codes.Select(c => c.Alpha2)];

    private IssuingCountry SingleCountry(bool strict)
    {
        var (codes, ambiguous) = ReadCountryCell(single: true, strict);
        return new(!ambiguous && codes is [var code] ? code : null, ambiguous);
    }

    private (IReadOnlyList<CountryCode> Codes, bool Ambiguous) ReadCountryCell(bool single, bool strict)
    {
        var (codes, ambiguous) = SourceValues.CountryValues(Raw, strict);
        ambiguous |= single && codes.Count > 1;
        if (ambiguous) Find(Ambiguous);
        else if (codes.Count == 0 && Value is not null) Find(PlaceholderText);
        return (codes, ambiguous);
    }

    internal Gender? ReadGender()
    {
        var gender = SourceValues.Gender(Raw);
        if (gender is null && Value is not null) Find(Unparseable);
        return gender;
    }

    internal PartyIdentification? ReadIdentification(string? type, IssuingCountry country, string? written)
    {
        if (Value is not { } number) return null;
        if (IdentificationNumbers.ComparableKey(number, type) is null) Find(Unparseable);
        return new PartyIdentification(type, number, country.Code?.Alpha2) { IssuingCountryAmbiguous = country.Ambiguous, TypeAsWritten = type == RegistrationNumberType ? written : null };
    }
}
