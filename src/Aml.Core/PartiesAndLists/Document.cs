using System.ComponentModel;
using System.Text.Json.Serialization;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists;

public sealed record Document(
    [property: Description("證件類型，例如 TW_NATIONAL_ID、PASSPORT")] string? Type,
    [property: Description("證件號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number,
    [property: Description("發證國（ISO 3166-1 alpha-2）")] string? IssuingCountry = null)
{
    private const string TaiwanTypePrefix = "TW_";
    private const string Taiwan = "TW";

    // Kept through a JSON round trip, so a TW_ type never implies Taiwan for an ambiguous issuing country.
    [Description("發證國無法明確判讀（AMBIGUOUS）；此時不由證件類型推定 TW")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IssuingCountryAmbiguous { get; init; }

    [Description("登記號碼在來源所載的證件種類原文（例如 統一編號、Registration Number）；台灣登記號碼須標為統一編號才可直接判定")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeAsWritten { get; init; }

    [property: Description("發證國；台灣證件類型隱含 TW")]
    public string? Country => IssuingCountry ?? CountryFromType;

    // A record built directly may still hold raw text, read strictly (SourceValues.IdentifierCountry).
    internal string? ComparedCountry() => IssuingCountryAmbiguous ? null
        : IssuingCountry is { } raw && (Countries.IsAlpha2(raw.Trim()) || SourceValues.NullIfPlaceholder(raw) is not null)
            ? SourceValues.IdentifierCountry(raw) : CountryFromType;

    private string? CountryFromType =>
        Type?.TrimStart().StartsWith(TaiwanTypePrefix, StringComparison.OrdinalIgnoreCase) == true ? Taiwan : null;

    internal DocumentType DocumentType => DocumentType.Of(Type);

    /// <summary>None for an IMO number, which identifies a vessel whatever its flag.</summary>
    internal string? KeyCountry() => DocumentType.IsImo ? null : ComparedCountry();

    internal string? ComparableNumber(bool person) =>
        DocumentType is not { IsNone: false } type || person && type.IsEntity || !type.IsImo && ComparedCountry() is null
            ? null : DocumentNumbers.ComparableKey(Number, type.Code);

    /// <summary>Equal exactly when <see cref="SameKind"/> holds and the comparable numbers are equal; Profile merging and the index post by it.</summary>
    internal string? DocumentKey() =>
        ComparableNumber(person: false) is { } number ? $"{DocumentType.Code}|{KeyCountry()}|{number}" : null;

    internal bool SameKind(Document other, bool person) =>
        DocumentType is { IsNone: false } type && type == other.DocumentType && !(person && type.IsEntity)
        && (type.IsImo || ComparedCountry() is { } country && country == other.ComparedCountry());

    internal bool IsComparableWith(Document other, bool person) =>
        SameKind(other, person) && ComparableNumber(person) is not null && other.ComparableNumber(person) is not null;
}
