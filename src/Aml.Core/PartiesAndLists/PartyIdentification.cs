using System.ComponentModel;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Core.PartiesAndLists;

public sealed record PartyIdentification(
    [property: Description("證件類型，例如 TW_NATIONAL_ID、PASSPORT")] string? Type,
    [property: Description("證件號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number,
    [property: Description("發證國（ISO 3166-1 alpha-2）")] string? IssuingCountry = null)
{
    private const string TaiwanTypePrefix = "TW_";

    [Description("發證國無法明確判讀（AMBIGUOUS）；此時不由證件類型推定 TW")]
    public bool IssuingCountryAmbiguous { get; init; }

    [Description("登記號碼在來源所載的證件種類原文（例如 統一編號、Registration Number）；台灣登記號碼須標為統一編號才可直接判定")]
    public string? TypeAsWritten { get; init; }

    [property: Description("發證國；台灣證件類型隱含 TW")]
    public string? Country => IssuingCountryAmbiguous ? null : IssuingCountry ?? CountryFromType?.Alpha2;

    internal CountryCode? ComparedCountry()
    {
        if (IssuingCountryAmbiguous) return null;
        return IssuingCountry is { } raw && (CountryCode.Of(raw.Trim()) is not null || SourceValues.NullIfPlaceholder(raw) is not null)
            ? SourceValues.IdentifierCountry(raw) : CountryFromType;
    }

    private CountryCode? CountryFromType =>
        Type?.TrimStart().StartsWith(TaiwanTypePrefix, StringComparison.OrdinalIgnoreCase) == true ? CountryCode.Taiwan : null;

    internal IdentificationType IdentificationType => IdentificationType.Of(Type);

    internal CountryCode? KeyCountry() => IdentificationType.IsImo ? null : ComparedCountry();

    internal string? ComparableNumber(bool person) =>
        IdentificationType is not { IsNone: false } type || person && type.IsEntity || !type.IsImo && ComparedCountry() is null
            ? null : IdentificationNumbers.ComparableKey(Number, type.Code);

    internal TaiwanNationalId? NationalId() =>
        IdentificationType.IsNationalId && ComparedCountry() == CountryCode.Taiwan ? TaiwanNationalId.Read(IdentificationNumbers.ComparableKey(Number, Type)) : null;

    internal string? IdentificationKey() =>
        ComparableNumber(person: false) is { } number ? $"{IdentificationType.Code}|{KeyCountry()}|{number}" : null;

    internal bool SameKind(PartyIdentification other, bool person) =>
        IdentificationType is { IsNone: false } type && type == other.IdentificationType && !(person && type.IsEntity)
        && (type.IsImo || ComparedCountry() is { } country && country == other.ComparedCountry());

    public bool IsComparableWith(PartyIdentification other, bool person) =>
        SameKind(other, person) && ComparableNumber(person) is not null && other.ComparableNumber(person) is not null;
}
