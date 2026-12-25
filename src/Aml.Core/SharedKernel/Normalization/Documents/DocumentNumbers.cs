using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.Documents;

public static partial class DocumentNumbers
{
    internal const int MinComparableLength = 4;

    internal static string Key(string n) => NameComparison.NameKey(CjkText.HalfWidth(n));

    public static string? ComparableKey(string? n, string? type = null)
    {
        if (SourceValues.NullIfPlaceholder(n) is not { } raw) return null;
        var value = TextFolding.HalfWidthAscii(raw);
        var canonicalType = DocumentType.Of(type);
        if (canonicalType.IsImo && value.StartsWith("IMO", StringComparison.OrdinalIgnoreCase)) value = value[3..].TrimStart();
        if (DateLike().IsMatch(value) || (!value.All(char.IsAsciiDigit) && PartialDate.Parse(value) is { Precision: not DatePrecision.Year }))
            return null;
        if (!OneNumber().IsMatch(value) || Labelled().IsMatch(value) || IsTwoNumbers(value)) return null;
        var key = string.Concat(value.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
        if (key.Length < MinComparableLength || key.Distinct().Count() == 1 || LetterMask().IsMatch(key) || IsPlaceholderNumber(key)) return null;
        if (canonicalType.IsNationalId && TaiwanNationalId.Read(key) is null) return null;
        if (canonicalType.IsRegistration && !key.Any(char.IsAsciiDigit)) return null;
        return key;
    }

    private static readonly HashSet<string> UniformNumberLabels = Labels("統一編號", "營利事業統一編號", "公司統一編號", "稅號/統一編號");
    private static readonly HashSet<string> GenericRegistrationLabels = Labels("公司登記", "商業登記",
        "Registration Number", "Company Registration", "Company Registration Number", "Company Identification Number");

    private static HashSet<string> Labels(params string[] labels) => labels.Select(LabelKey).ToHashSet(StringComparer.Ordinal);

    private static string LabelKey(string label) => TextSpacing.RemoveWhiteSpace(TextFolding.Nfkc(label)).ToUpperInvariant();

    public static bool IsRegistrationLabel(string? label) =>
        label is not null && (UniformNumberLabels.Contains(LabelKey(label)) || GenericRegistrationLabels.Contains(LabelKey(label)));

    public static bool IsUniformNumberLabel(string? label) => label is not null && UniformNumberLabels.Contains(LabelKey(label));

    public const string BusinessNumberCountry = "TW";

    private static readonly int[] BusinessNumberWeights = [1, 2, 1, 2, 1, 2, 4, 1];

    public static bool IsValidBusinessNumber(string key)
    {
        if (key.Length != BusinessNumberWeights.Length || !key.All(char.IsAsciiDigit)) return false;
        var total = key.Select((c, i) => (c - '0') * BusinessNumberWeights[i]).Sum(product => product / 10 + product % 10);
        return total % 5 == 0 || key[6] == '7' && (total + 1) % 5 == 0;
    }

    internal static bool IsPlaceholderNumber(string key)
    {
        if (TaiwanNationalId.Read(key) is not null) return false;
        var digits = key.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray());
        if (digits.Length < 2 || !digits.All(char.IsAsciiDigit)) return false;
        if (digits.Distinct().Count() == 1) return true;
        if (digits.Length != key.Length) return false;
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
