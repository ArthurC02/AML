
namespace Aml.Core.SharedKernel.Normalization.Documents;

internal readonly record struct TaiwanNationalId
{
    internal const string Letters = "ABCDEFGHJKLMNPQRSTUVXYWZIO";

    internal const string GenderDigits = "12";

    private const int Length = 10;

    private TaiwanNationalId(string key) => Key = key;

    internal string Key { get; }

    internal static TaiwanNationalId? Read(string? key) =>
        key is { Length: Length } && Letters.Contains(key[0], StringComparison.Ordinal) && GenderDigits.Contains(key[1], StringComparison.Ordinal)
        && key.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0 && CheckDigit(key) == key[9]
            ? new TaiwanNationalId(key) : null;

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

    internal bool IsWrittenIn(string written) => DocumentNumbers.Key(written).Contains(Key, StringComparison.Ordinal);
}
