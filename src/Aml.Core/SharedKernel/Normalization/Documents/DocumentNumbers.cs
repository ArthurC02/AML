using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.SharedKernel.Normalization.Documents;

public static partial class DocumentNumbers
{
    internal const int MinComparableLength = 4;

    /// <summary>Loose: none of <see cref="ComparableKey"/>'s checks; a mask marker (? or *) stays in the key as ?.</summary>
    internal static string Key(string n) => NameComparison.NameKey(CjkText.HalfWidth(n));

    /// <summary>Null for a non-value.</summary>
    public static string? ComparableKey(string? n, string? type = null)
    {
        if (SourceValues.NullIfPlaceholder(n) is not { } raw) return null;
        var value = TextFolding.HalfWidthAscii(raw);
        var canonicalType = DocumentType.Of(type);
        // The vessel standard writes its seven digits with an optional IMO prefix.
        if (canonicalType.IsImo && value.StartsWith("IMO", StringComparison.OrdinalIgnoreCase)) value = value[3..].TrimStart();
        // A date written with separators is no number; bare digits (19850615) are.
        if (DateLike().IsMatch(value) || (!value.All(char.IsAsciiDigit) && PartialDate.Parse(value) is { Precision: not DatePrecision.Year }))
            return null;
        if (!OneNumber().IsMatch(value) || Labelled().IsMatch(value) || IsTwoNumbers(value)) return null;
        var key = string.Concat(value.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
        if (key.Length < MinComparableLength || key.Distinct().Count() == 1 || LetterMask().IsMatch(key) || IsPlaceholderNumber(key)) return null;
        if (canonicalType.IsNationalId && TaiwanNationalId.Read(key) is null) return null;
        // A registration "number" without a digit (UNREGISTERED, PENDING) is a status word, not a number.
        if (canonicalType.IsRegistration && !key.Any(char.IsAsciiDigit)) return null;
        return key;
    }

    // Unconfirmed against the bank's and the list vendor's exports. Only a uniform-number label lets a Taiwan number
    // conclude; the generic ones compare but never conclude.
    private static readonly HashSet<string> UniformNumberLabels = Labels("統一編號", "營利事業統一編號", "公司統一編號", "稅號/統一編號");
    private static readonly HashSet<string> GenericRegistrationLabels = Labels("公司登記", "商業登記",
        "Registration Number", "Company Registration", "Company Registration Number", "Company Identification Number");

    private static HashSet<string> Labels(params string[] labels) => labels.Select(LabelKey).ToHashSet(StringComparer.Ordinal);

    private static string LabelKey(string label) => TextSpacing.RemoveWhiteSpace(TextFolding.Nfkc(label)).ToUpperInvariant();

    public static bool IsRegistrationLabel(string? label) =>
        label is not null && (UniformNumberLabels.Contains(LabelKey(label)) || GenericRegistrationLabels.Contains(LabelKey(label)));

    public static bool IsUniformNumberLabel(string? label) => label is not null && UniformNumberLabels.Contains(LabelKey(label));

    /// <summary>The country of the business number <see cref="IsValidBusinessNumber"/> checks.</summary>
    public const string BusinessNumberCountry = "TW";

    private static readonly int[] BusinessNumberWeights = [1, 2, 1, 2, 1, 2, 4, 1];

    /// <summary>The Ministry of Finance's check in force since 2023 (divisible by 5; a 7th digit 7 may also count one more).</summary>
    public static bool IsValidBusinessNumber(string key)
    {
        if (key.Length != BusinessNumberWeights.Length || !key.All(char.IsAsciiDigit)) return false;
        var total = key.Select((c, i) => (c - '0') * BusinessNumberWeights[i]).Sum(product => product / 10 + product % 10);
        return total % 5 == 0 || key[6] == '7' && (total + 1) % 5 == 0;
    }

    /// <summary>
    /// P0000000 or 1234567. Not caught: a run after a letter (P1234567), a run that wraps (8901234). A valid Taiwan national
    /// ID is never caught (F222222222 is one).
    /// </summary>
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

    // AB 1234567, NO-1234567 and ID-1234567 are numbers; ID A123456789 and PASSPORT-P00123456 are labelled.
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

    // A mixed run (AXOX12345) is a number.
    [GeneratedRegex("XXX|OOO")]
    private static partial Regex LetterMask();
}
