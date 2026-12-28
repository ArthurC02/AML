using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.Identifications;

public static partial class IdentificationNumbers
{
    internal const int MinComparableLength = 4;

    private static readonly int[] BusinessNumberWeights = [1, 2, 1, 2, 1, 2, 4, 1];
    private static readonly HashSet<string> UniformNumberLabels = Labels("統一編號", "營利事業統一編號", "公司統一編號", "稅號/統一編號");
    private static readonly HashSet<string> GenericRegistrationLabels = Labels("公司登記", "商業登記",
        "Registration Number", "Company Registration", "Company Registration Number", "Company Identification Number");
    private static readonly HashSet<string> NationalIdLabels = Labels("身分證統一編號", "國民身分證統一編號", "國民身分證", "中華民國身分證", "身分證", "身份證", "身分證字號");
    private static readonly HashSet<string> ResidentCertificateLabels = Labels("居留證", "外僑居留證");
    private static readonly HashSet<string> PassportLabels = Labels("護照", "中華民國護照", "Passport", "Passport No.");

    public static string? ComparableKey(string? n, string? type = null) =>
        SourceValues.NullIfPlaceholder(n) is { } written ? ComparableKey(TextFolding.HalfWidthAscii(written), IdentificationType.Of(type)) : null;

    private static string? ComparableKey(string written, IdentificationType type)
    {
        var number = type.IsImo && written.StartsWith("IMO", StringComparison.OrdinalIgnoreCase) ? written[3..].TrimStart() : written;
        return !IsDate(number) && IsOneNumber(number) && KeyOf(number) is var key && IsComparable(key, type) ? key : null;
    }

    private static string KeyOf(string number) => string.Concat(number.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    private static bool IsDate(string value) =>
        DateLike().IsMatch(value) || (!value.All(char.IsAsciiDigit) && PartialDate.Parse(value) is { Precision: not DatePrecision.Year });

    private static bool IsOneNumber(string value) => OneNumber().IsMatch(value) && !Labelled().IsMatch(value) && !IsTwoNumbers(value);

    private static bool IsComparable(string key, IdentificationType type) =>
        key.Length >= MinComparableLength && key.Distinct().Count() > 1 && !LetterMask().IsMatch(key) && !IsPlaceholderNumber(key)
        && (!type.IsNationalId || TaiwanNationalId.Read(key) is not null)
        && (!type.IsResidentCertificate || TaiwanResidentCertificate.IsNumber(key))
        && (!type.IsRegistration || key.Any(char.IsAsciiDigit));

    private static HashSet<string> Labels(params string[] labels) => labels.Select(LabelKey).ToHashSet(StringComparer.Ordinal);

    private static string LabelKey(string label) => TextSpacing.RemoveWhiteSpace(TextFolding.Nfkc(label)).ToUpperInvariant();

    public static bool IsRegistrationLabel(string? label) =>
        label is not null && (UniformNumberLabels.Contains(LabelKey(label)) || GenericRegistrationLabels.Contains(LabelKey(label)));

    public static string? PersonTypeOfLabel(string? label, CountryCode? issuedBy)
    {
        var key = LabelKey(label ?? "");
        if (PassportLabels.Contains(key)) return IdentificationType.Passport;
        if (issuedBy is not null && issuedBy != CountryCode.Taiwan) return null;
        if (NationalIdLabels.Contains(key)) return IdentificationType.NationalId;
        return ResidentCertificateLabels.Contains(key) ? IdentificationType.ResidentCertificate : null;
    }

    public static string? BankTypeOfProfileLabel(string label, CountryCode? issuedBy) => (SourceValues.NullIfPlaceholder(label)?.ToUpperInvariant(), issuedBy == CountryCode.Taiwan) switch
    {
        ("NATIONAL ID" or "NATIONAL ID NO." or "NATIONAL IDENTIFICATION NO." or "NATIONAL IDENTIFICATION NUMBER", true) => IdentificationType.NationalId,
        ("RESIDENT CERTIFICATE", true) => IdentificationType.ResidentCertificate,
        var (written, ofTaiwan) when PersonTypeOfLabel(written, issuedBy) is { } type && (ofTaiwan || type == IdentificationType.Passport) => type,
        var (written, _) when IsRegistrationLabel(written) => IdentificationType.RegistrationNumber,
        ("IMO" or "IMO NUMBER" or "IMO NO.", _) => IdentificationType.ImoNumber,
        var (other, _) => other,
    };

    public static bool IsUniformNumberLabel(string? label) => label is not null && UniformNumberLabels.Contains(LabelKey(label));

    public static bool IsValidBusinessNumber(string key) =>
        key.Length == BusinessNumberWeights.Length && key.All(char.IsAsciiDigit)
        && key.Select((c, i) => (c - '0') * BusinessNumberWeights[i]).Sum(product => product / 10 + product % 10) is var total
        && (total % 5 == 0 || key[6] == '7' && (total + 1) % 5 == 0);

    internal static bool IsPlaceholderNumber(string key)
    {
        var digits = key.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray());
        return digits.Length >= 2 && digits.All(char.IsAsciiDigit) && TaiwanNationalId.Read(key) is null
            && (digits.Distinct().Count() == 1 || digits.Length == key.Length && IsConsecutive(digits));
    }

    private static bool IsConsecutive(string digits)
    {
        var step = digits[1] - digits[0];
        return step is 1 or -1 && digits.Zip(digits[1..], (a, b) => b - a).All(d => d == step);
    }

    [GeneratedRegex(@"^(?:[0-9]{2,4}[-./][0-9]{1,2}[-./][0-9]{1,2}|[0-9]{4}[-./][0-9]{1,2})$")]
    private static partial Regex DateLike();

    [GeneratedRegex(@"^[A-Za-z0-9]+(?:[\p{Pd}./\s]+[A-Za-z0-9]+)*(?:\([A-Za-z0-9]\))?$")]
    private static partial Regex OneNumber();

    [GeneratedRegex(@"^(?:(?:ID|NO\.?|PASSPORT|DOC|DOCUMENT|NUMBER|DOB)\s|(?:PASSPORT|DOC|DOCUMENT|NUMBER|DOB)[-.]|NO\.[0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Labelled();

    [GeneratedRegex(@"[\p{Pd}.]+")]
    private static partial Regex PunctuationSeparator();

    private static bool IsTwoNumbers(string value) =>
        value.Replace('/', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Count(IsNumberToken) > 1
        || PunctuationSeparator().Split(value).Count(part => IsNumberToken(part) && part.Any(char.IsAsciiLetter)) > 1;

    private static bool IsNumberToken(string part) =>
        part.Length >= MinComparableLength && part.All(char.IsAsciiLetterOrDigit) && part.Any(char.IsAsciiDigit);

    [GeneratedRegex("XXX|OOO")]
    private static partial Regex LetterMask();
}
