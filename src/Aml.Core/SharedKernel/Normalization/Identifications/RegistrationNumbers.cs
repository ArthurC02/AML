namespace Aml.Core.SharedKernel.Normalization.Identifications;

public static class RegistrationNumbers
{
    private static readonly int[] BusinessNumberWeights = [1, 2, 1, 2, 1, 2, 4, 1];

    private static readonly Dictionary<CountryCode, Func<string, bool>> FormatByCountry = new()
    {
        [CountryCode.Taiwan] = IsValidBusinessNumber,
    };

    public static bool IsValid(string key, CountryCode? country) =>
        country is not null && FormatByCountry.TryGetValue(country, out var valid) && valid(key);

    internal static bool IsValidImo(string key) =>
        key.Length == 7 && key.All(char.IsAsciiDigit) && Enumerable.Range(0, 6).Sum(i => (key[i] - '0') * (7 - i)) % 10 == key[6] - '0';

    private static bool IsValidBusinessNumber(string key) =>
        key.Length == BusinessNumberWeights.Length && key.All(char.IsAsciiDigit)
        && key.Select((c, i) => (c - '0') * BusinessNumberWeights[i]).Sum(product => product / 10 + product % 10) is var total
        && (total % 5 == 0 || key[6] == '7' && (total + 1) % 5 == 0);
}
