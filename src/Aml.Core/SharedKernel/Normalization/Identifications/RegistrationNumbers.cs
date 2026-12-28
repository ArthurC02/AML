namespace Aml.Core.SharedKernel.Normalization.Identifications;

internal static class RegistrationNumbers
{
    private static readonly Dictionary<CountryCode, Func<string, bool>> FormatByCountry = new()
    {
        [CountryCode.Taiwan] = IdentificationNumbers.IsValidBusinessNumber,
    };

    public static bool IsValid(string key, CountryCode? country) =>
        country is not null && FormatByCountry.TryGetValue(country, out var valid) && valid(key);

    public static bool IsValidImo(string key) =>
        key.Length == 7 && key.All(char.IsAsciiDigit) && Enumerable.Range(0, 6).Sum(i => (key[i] - '0') * (7 - i)) % 10 == key[6] - '0';
}
