using System.Text.RegularExpressions;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Normalization;

public static partial class DocumentNumbers
{
    internal const int MinComparableLength = 4;
    internal const string NationalIdType = "TW_NATIONAL_ID";
    internal const string ImoNumberType = "IMO_NUMBER";
    internal const string RegistrationNumberType = "REGISTRATION_NUMBER";

    internal static string Key(string n) => NameComparison.NameKey(CjkText.HalfWidth(n));

    /// <summary>
    /// The comparison key of one real document number; null for a non-value.
    /// </summary>
    public static string? ComparableKey(string? n, string? type = null)
    {
        if (SourceValues.NullIfPlaceholder(n) is not { } raw) return null;
        var value = new string(raw.Select(c => c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 0xFEE0) : c).ToArray());
        var canonicalType = TypeKey(type);
        // The vessel standard writes its seven digits with an optional IMO prefix.
        if (canonicalType == ImoNumberType && value.StartsWith("IMO", StringComparison.OrdinalIgnoreCase)) value = value[3..].TrimStart();
        // A date written with separators (1980-05-20, 1980.05.20, 1980-05, 069/05/20, 12 March 1950); bare digits
        // (19850615) are a number.
        if (DateLike().IsMatch(value) || (!value.All(char.IsAsciiDigit) && PartialDate.Parse(value) is { Precision: not DatePrecision.Year }))
            return null;
        if (!OneNumber().IsMatch(value) || Labelled().IsMatch(value) || IsTwoNumbers(value)) return null;
        var key = string.Concat(value.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();
        if (key.Length < MinComparableLength || key.Distinct().Count() == 1 || LetterMask().IsMatch(key)) return null;
        if (canonicalType == NationalIdType && !HasTaiwanNationalIdCheckDigit(key)) return null;
        return key;
    }

    internal static string? TypeKey(string? type) => SourceValues.NullIfPlaceholder(type)?.ToUpperInvariant();

    internal static bool IsEntityType(string? type) => TypeKey(type) is RegistrationNumberType or ImoNumberType;

    internal static string? ComparableNumber(Document d, bool person) =>
        TypeKey(d.Type) is not { } type || person && IsEntityType(type) || type != ImoNumberType && d.ComparedCountry() is null
            ? null : ComparableKey(d.Number, type);

    /// <summary>
    /// One string two documents share exactly when <see cref="SameKind"/> holds and their <see cref="ComparableNumber"/>s
    /// are equal: type, compared issuing country (none for an IMO number) and number; null when the document gives no
    /// comparable number. Profile merging and the index's document route post Profiles by it.
    /// </summary>
    internal static string? ComparableDocumentKey(Document d, bool person) =>
        ComparableNumber(d, person) is { } number && TypeKey(d.Type) is { } type
            ? $"{type}|{(type == ImoNumberType ? "" : d.ComparedCountry())}|{number}" : null;

    internal static bool SameKind(Document a, Document b, bool person) =>
        TypeKey(a.Type) is { } type && type == TypeKey(b.Type) && (!person || !IsEntityType(type))
        && (type == ImoNumberType || a.ComparedCountry() is { } country && country == b.ComparedCountry());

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

    /// <summary>
    /// The number's key has the form of a Taiwan national ID (a letter, gender digit 1 or 2, seven digits) and its check digit.
    /// The check digit catches most typing errors, but some substitutions and swaps pass.
    /// </summary>
    internal static bool IsTaiwanNationalId(string? n) => ComparableKey(n, NationalIdType) is not null;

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
