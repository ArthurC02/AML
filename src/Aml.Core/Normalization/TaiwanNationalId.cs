using Aml.Core.Shared;

namespace Aml.Core.Normalization;

/// <summary>
/// A Taiwan national ID (identity-rules.md#hard-conflict-gate): ten characters, a letter of <see cref="Letters"/>, a gender
/// digit, eight digits, the last a check digit. It exists only for a key with that format and check digit, read as the
/// comparison key is written (upper case, no separators); anything else, a mask or lower case included, is none.
/// </summary>
internal readonly record struct TaiwanNationalId
{
    /// <summary>The first letter's codes, 10 to 35 in this order.</summary>
    internal const string Letters = "ABCDEFGHJKLMNPQRSTUVXYWZIO";

    /// <summary>The second character: 1 for a man, 2 for a woman.</summary>
    internal const string GenderDigits = "12";

    /// <summary>Two IDs at least this many positions apart are materially different (NATIONAL_ID_CONFLICT; Taiwan's value).</summary>
    internal const int MaterialDifference = 3;

    private const int Length = 10;

    private TaiwanNationalId(string key) => Key = key;

    internal string Key { get; }

    /// <summary>The ID <paramref name="key"/> is; none without the format and the check digit.</summary>
    internal static TaiwanNationalId? Read(string? key) =>
        key is { Length: Length } && Letters.Contains(key[0], StringComparison.Ordinal) && GenderDigits.Contains(key[1], StringComparison.Ordinal)
        && key.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0 && CheckDigit(key) == key[9]
            ? new TaiwanNationalId(key) : null;

    /// <summary>The check digit of an ID whose first nine characters (a letter of <see cref="Letters"/> and eight digits) are <paramref name="id"/>'s.</summary>
    internal static char CheckDigit(string id)
    {
        var code = Letters.IndexOf(id[0], StringComparison.Ordinal) + 10;
        var sum = code / 10 + code % 10 * 9;
        for (var i = 1; i <= 8; i++) sum += (id[i] - '0') * (9 - i);
        return (char)('0' + (10 - sum % 10) % 10);
    }

    internal Gender Gender => Key[1] == GenderDigits[0] ? Gender.Male : Gender.Female;

    internal int DifferingPositions(TaiwanNationalId other)
    {
        var count = 0;
        for (var i = 0; i < Length; i++) count += Key[i] == other.Key[i] ? 0 : 1;
        return count;
    }

    internal bool IsMateriallyDifferent(TaiwanNationalId other) => DifferingPositions(other) >= MaterialDifference;
}
