namespace Aml.Core.Identity;

/// <summary>
/// What an entity identifier must be for an equal number to conclude MATCH
/// (identity-adjudication.md#direct-entity-identifier-match; the briefing session's limits): a registration number valid in
/// its jurisdiction, one country profile today, Taiwan (a jurisdiction without a format here never concludes); a ship's IMO
/// number, which has no jurisdiction, valid by its check digit.
/// </summary>
internal static class RegistrationNumbers
{
    private static readonly Dictionary<string, Func<string, bool>> FormatByCountry = new(StringComparer.Ordinal)
    {
        [TaiwanIdentity.RegistrationCountry] = TaiwanIdentity.IsValidBusinessNumber,
    };

    /// <summary><paramref name="key"/> (a comparable key) is a valid registration number of <paramref name="country"/>.</summary>
    public static bool IsValid(string key, string? country) =>
        country is not null && FormatByCountry.TryGetValue(country, out var valid) && valid(key);

    /// <summary>
    /// <paramref name="key"/> (a comparable key, the IMO prefix already dropped) is a valid IMO ship number: seven digits, the
    /// last one the last digit of d1×7 + d2×6 + d3×5 + d4×4 + d5×3 + d6×2.
    /// </summary>
    public static bool IsValidImo(string key) =>
        key.Length == 7 && key.All(char.IsAsciiDigit) && Enumerable.Range(0, 6).Sum(i => (key[i] - '0') * (7 - i)) % 10 == key[6] - '0';
}
