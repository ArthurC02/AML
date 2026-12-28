using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.SharedKernel.Normalization.Identifications;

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

    internal int DifferingPositions(TaiwanNationalId other) => Key.Zip(other.Key).Count(pair => pair.First != pair.Second);

    internal bool IsWrittenIn(string written) => NameComparison.NameKey(written).Contains(Key, StringComparison.Ordinal);
}
