using System.Text.RegularExpressions;
using Aml.Core.Shared;

namespace Aml.Core.Normalization;

public static partial class DocumentNumbers
{
    internal const int MinComparableLength = 4;
    internal const string NationalIdType = "TW_NATIONAL_ID";
    internal const string ImoNumberType = "IMO_NUMBER";
    internal const string RegistrationNumberType = "REGISTRATION_NUMBER";

    /// <summary>
    /// The loose key of any written number: full-width digits folded, then <see cref="NameComparison.NameKey"/> (NFKC, letters and
    /// digits kept upper-cased, spaces and punctuation dropped). It applies none of <see cref="ComparableKey"/>'s checks: an other identifier's equality and the
    /// number that cancels a national ID conflict.
    /// </summary>
    internal static string Key(string n) => NameComparison.NameKey(CjkText.HalfWidth(n));

    /// <summary>
    /// The comparison key of one real document number; null for a non-value.
    /// </summary>
    public static string? ComparableKey(string? n, string? type = null)
    {
        if (SourceValues.NullIfPlaceholder(n) is not { } raw) return null;
        var value = TextFolding.HalfWidthAscii(raw);
        var canonicalType = TypeKey(type);
        // The vessel standard writes its seven digits with an optional IMO prefix.
        if (canonicalType == ImoNumberType && value.StartsWith("IMO", StringComparison.OrdinalIgnoreCase)) value = value[3..].TrimStart();
        // A date written with separators (1980-05-20, 1980.05.20, 1980-05, 069/05/20, 12 March 1950); bare digits
        // (19850615) are a number.
        if (DateLike().IsMatch(value) || (!value.All(char.IsAsciiDigit) && PartialDate.Parse(value) is { Precision: not DatePrecision.Year }))
            return null;
        if (!OneNumber().IsMatch(value) || Labelled().IsMatch(value) || IsTwoNumbers(value)) return null;
        var key = string.Concat(value.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
        if (key.Length < MinComparableLength || key.Distinct().Count() == 1 || LetterMask().IsMatch(key) || IsPlaceholderNumber(key)) return null;
        if (canonicalType == NationalIdType && !HasTaiwanNationalIdCheckDigit(key)) return null;
        // A registration "number" without a digit (UNREGISTERED, PENDING) is a status word, not a number.
        if (canonicalType == RegistrationNumberType && !key.Any(char.IsAsciiDigit)) return null;
        return key;
    }

    internal static string? TypeKey(string? type) => SourceValues.NullIfPlaceholder(type)?.ToUpperInvariant();

    internal static bool IsEntityType(string? type) => TypeKey(type) is RegistrationNumberType or ImoNumberType;

    // The labels a legal person's document is read as a registration number under (extraction-and-normalization.md#documents),
    // compared with width folded, white space dropped and in any case. The briefing session's vocabulary, unconfirmed against
    // the bank's and the list vendor's exports. Only a uniform-number label says the number is Taiwan's 統一編號 (稅號/統一編號
    // is the customer's tax field); the generic ones compare but never conclude (identity-adjudication.md#direct-entity-identifier-match).
    private static readonly HashSet<string> UniformNumberLabels = Labels("統一編號", "營利事業統一編號", "公司統一編號", "稅號/統一編號");
    private static readonly HashSet<string> GenericRegistrationLabels = Labels("公司登記", "商業登記",
        "Registration Number", "Company Registration", "Company Registration Number", "Company Identification Number");

    private static HashSet<string> Labels(params string[] labels) => labels.Select(LabelKey).ToHashSet(StringComparer.Ordinal);

    private static string LabelKey(string label) => TextSpacing.RemoveWhiteSpace(TextFolding.Nfkc(label)).ToUpperInvariant();

    /// <summary>A label a legal person's document is read as a <c>REGISTRATION_NUMBER</c> under: a uniform-number label or a generic one.</summary>
    public static bool IsRegistrationLabel(string? label) =>
        label is not null && (UniformNumberLabels.Contains(LabelKey(label)) || GenericRegistrationLabels.Contains(LabelKey(label)));

    /// <summary>A label naming Taiwan's uniform number (統一編號): only such a label lets a Taiwan registration number conclude.</summary>
    public static bool IsUniformNumberLabel(string? label) => label is not null && UniformNumberLabels.Contains(LabelKey(label));

    internal const string PassportType = "PASSPORT";
    internal const string ResidentCertificateType = "TW_RESIDENT_CERTIFICATE";

    /// <summary>
    /// A type the product knows to be issued to one natural person: the Taiwan national ID, a passport, the Taiwan resident
    /// certificate. The entity types (registration number, IMO number) and any other or free-text type (a household card)
    /// are not: agreeing on such a number does not identify one person.
    /// </summary>
    internal static bool IsPersonUniqueType(string? type) => TypeKey(type) is NationalIdType or PassportType or ResidentCertificateType;

    /// <summary>
    /// A placeholder written as a number: after an optional letter prefix every digit is the same (P0000000, AB1111111), or
    /// the number is digits only and one plain ascending or descending run over its whole length (1234567, 0123456,
    /// 7654321). Not caught: a run after a letter (P1234567), a run that wraps (8901234), digits before a letter
    /// (0000000A). A number with a valid Taiwan national ID check digit is never caught (F222222222 is one).
    /// </summary>
    private static bool IsPlaceholderNumber(string key)
    {
        if (HasTaiwanNationalIdCheckDigit(key)) return false;
        var digits = key.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray());
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) return false;
        if (digits.Distinct().Count() == 1) return true;
        if (digits.Length != key.Length) return false;
        var step = digits[1] - digits[0];
        return step is 1 or -1 && digits.Zip(digits[1..], (a, b) => b - a).All(d => d == step);
    }

    [GeneratedRegex(@"^(?:[0-9]{2,4}[-./][0-9]{1,2}[-./][0-9]{1,2}|[0-9]{4}[-./][0-9]{1,2})$")]
    private static partial Regex DateLike();

    // ASCII letters and digits only (a letter with a diacritic, a colon, a CJK label are refused here), with an optional
    // check character in brackets: A123456(A), A123456(0).
    [GeneratedRegex(@"^[A-Za-z0-9]+(?:[\p{Pd}./\s]+[A-Za-z0-9]+)*(?:\([A-Za-z0-9]\))?$")]
    private static partial Regex OneNumber();

    // A label word followed by white space (ID A123456789, NO. 1234567, DOC P00123456); an unmistakable label word
    // followed by - or . (PASSPORT-P00123456, DOB.19800520); NO. followed by a digit. AB 1234567, NO-1234567 and
    // ID-1234567 are numbers. A label followed by : or ：, 證號 or 號碼 never passes OneNumber.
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

    // A mask: three or more of the same X or O (XXX, ooo after upper-casing); a mixed run (AXOX12345) is a number.
    [GeneratedRegex("XXX|OOO")]
    private static partial Regex LetterMask();

    // Letter codes of the Taiwan national ID, 10 to 35 in this order.
    private const string NationalIdLetters = "ABCDEFGHJKLMNPQRSTUVXYWZIO";

    private static bool HasTaiwanNationalIdCheckDigit(string id) =>
        id.Length == 10 && NationalIdLetters.Contains(id[0], StringComparison.Ordinal) && id[1] is '1' or '2'
        && id[2..].All(char.IsAsciiDigit) && TaiwanNationalIdCheckDigit(id) == id[9];

    /// <summary>The check digit of a Taiwan national ID whose first nine characters (an upper-case letter and eight digits) are <paramref name="id"/>'s.</summary>
    internal static char TaiwanNationalIdCheckDigit(string id)
    {
        var code = NationalIdLetters.IndexOf(id[0], StringComparison.Ordinal) + 10;
        var sum = code / 10 + code % 10 * 9;
        for (var i = 1; i <= 8; i++) sum += (id[i] - '0') * (9 - i);
        return (char)('0' + (10 - sum % 10) % 10);
    }
}
