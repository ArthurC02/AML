using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.Identifications;

public static class IdentificationLabels
{
    private static readonly HashSet<string> UniformNumber = Keyed("統一編號", "營利事業統一編號", "公司統一編號", "稅號/統一編號");
    private static readonly HashSet<string> GenericRegistration = Keyed("公司登記", "商業登記",
        "Registration Number", "Company Registration", "Company Registration Number", "Company Identification Number");
    private static readonly HashSet<string> NationalId = Keyed("身分證統一編號", "國民身分證統一編號", "國民身分證", "中華民國身分證", "身分證", "身份證", "身分證字號");
    private static readonly HashSet<string> ResidentCertificate = Keyed("居留證", "外僑居留證");
    private static readonly HashSet<string> Passport = Keyed("護照", "中華民國護照", "Passport", "Passport No.");
    private static readonly HashSet<string> ListedNationalId = Keyed("National ID", "National ID No.", "National Identification No.", "National Identification Number");
    private static readonly HashSet<string> ListedResidentCertificate = Keyed("Resident Certificate");
    private static readonly HashSet<string> ListedImoNumber = Keyed("IMO", "IMO Number", "IMO No.");

    public static bool IsUniformNumber(string? label) => label is not null && UniformNumber.Contains(Key(label));

    public static bool IsRegistration(string? label) => IsUniformNumber(label) || (label is not null && GenericRegistration.Contains(Key(label)));

    public static string? PersonType(string? label, CountryCode? issuedBy) =>
        TypeOf(Key(label ?? ""), ofTaiwan: issuedBy is null || issuedBy == CountryCode.Taiwan);

    public static string? ListedType(string label, CountryCode? issuedBy)
    {
        if (SourceValues.NullIfPlaceholder(label) is not { } written) return null;
        var (key, ofTaiwan) = (Key(written), issuedBy == CountryCode.Taiwan);
        if (ofTaiwan && ListedNationalId.Contains(key)) return IdentificationType.NationalId;
        if (ofTaiwan && ListedResidentCertificate.Contains(key)) return IdentificationType.ResidentCertificate;
        if (ListedImoNumber.Contains(key)) return IdentificationType.ImoNumber;
        return TypeOf(key, ofTaiwan) ?? (IsRegistration(written) ? IdentificationType.RegistrationNumber : written.ToUpperInvariant());
    }

    private static string? TypeOf(string key, bool ofTaiwan)
    {
        if (Passport.Contains(key)) return IdentificationType.Passport;
        if (!ofTaiwan) return null;
        if (NationalId.Contains(key)) return IdentificationType.NationalId;
        return ResidentCertificate.Contains(key) ? IdentificationType.ResidentCertificate : null;
    }

    private static HashSet<string> Keyed(params string[] labels) => labels.Select(Key).ToHashSet(StringComparer.Ordinal);

    private static string Key(string label) => TextSpacing.RemoveWhiteSpace(TextFolding.Nfkc(label)).ToUpperInvariant();
}
