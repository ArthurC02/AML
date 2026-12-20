namespace Aml.Core.SharedKernel.Normalization.Documents;

/// <summary>A jurisdiction without a format here never concludes MATCH.</summary>
internal static class RegistrationNumbers
{
    private static readonly Dictionary<string, Func<string, bool>> FormatByCountry = new(StringComparer.Ordinal)
    {
        [DocumentNumbers.BusinessNumberCountry] = DocumentNumbers.IsValidBusinessNumber,
    };

    public static bool IsValid(string key, string? country) =>
        country is not null && FormatByCountry.TryGetValue(country, out var valid) && valid(key);

    /// <summary><paramref name="key"/> has the IMO prefix already dropped.</summary>
    public static bool IsValidImo(string key) =>
        key.Length == 7 && key.All(char.IsAsciiDigit) && Enumerable.Range(0, 6).Sum(i => (key[i] - '0') * (7 - i)) % 10 == key[6] - '0';
}
