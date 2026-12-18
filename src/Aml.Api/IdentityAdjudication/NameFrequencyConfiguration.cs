using System.Globalization;
using Aml.Core.IdentityAdjudication.DirectMatches;

namespace Aml.Api.IdentityAdjudication;

/// <summary>NameFrequency:* (identity-adjudication.md#direct-name-and-birth-match). Anything else under NameFrequency is
/// refused, so a mistyped key cannot leave the defaults silently in force.</summary>
internal static class NameFrequencyConfiguration
{
    public static NameFrequencyPolicy Read(IConfiguration configuration)
    {
        var nameFrequency = NameFrequencyPolicy.Default;
        var nameFrequencySection = configuration.GetSection("NameFrequency");
        if (nameFrequencySection.Value is { Length: > 0 } scalar)
            throw new InvalidOperationException($"NameFrequency must hold one section per country (NameFrequency:<CC>:DependenceFactor, NameFrequency:<CC>:MaxNamesakes), not the value '{scalar}'.");
        foreach (var country in nameFrequencySection.GetChildren())
            nameFrequency = nameFrequency.With(country.Key, CountrySettings(country, nameFrequency));
        return nameFrequency;
    }

    private static readonly string[] Keys = [nameof(NameFrequencySettings.DependenceFactor), nameof(NameFrequencySettings.MaxNamesakes)];

    private static NameFrequencySettings CountrySettings(IConfigurationSection country, NameFrequencyPolicy nameFrequency)
    {
        var known = nameFrequency.For(country.Key) ?? throw new InvalidOperationException(
            $"NameFrequency:{country.Key} has no name statistics profile; countries with one: {string.Join(", ", nameFrequency.Countries.Select(c => c.Profile.Country))}.");
        RequireSettingsOnly(country);
        var factor = country[Keys[0]] is not { } rawFactor ? known.Settings.DependenceFactor
            : double.TryParse(rawFactor, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var f)
                && f is >= NameFrequencySettings.MinDependenceFactor and <= NameFrequencySettings.MaxDependenceFactor ? f
            : throw new InvalidOperationException($"NameFrequency:{country.Key}:{Keys[0]} must be a number in 1..1000, not '{rawFactor}'.");
        var limit = country[Keys[1]] is not { } rawLimit ? known.Settings.MaxNamesakes
            : int.TryParse(rawLimit, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
                && m is >= NameFrequencySettings.MinMaxNamesakes and <= NameFrequencySettings.MaxMaxNamesakes ? m
            : throw new InvalidOperationException($"NameFrequency:{country.Key}:{Keys[1]} must be a whole number in 1..1000000, not '{rawLimit}'.");
        return new NameFrequencySettings(factor, limit);
    }

    private static void RequireSettingsOnly(IConfigurationSection country)
    {
        if (country.Value is { Length: > 0 } value)
            throw new InvalidOperationException($"NameFrequency:{country.Key} must hold {string.Join(" and ", Keys)}, not the value '{value}'.");
        if (country.GetChildren().FirstOrDefault(k => !Keys.Contains(k.Key, StringComparer.OrdinalIgnoreCase)) is { } unknown)
            throw new InvalidOperationException($"NameFrequency:{country.Key}:{unknown.Key} is not a setting; the settings are {string.Join(" and ", Keys)}.");
        // An array, an object or a sub-key holds no value of its own and would leave the number unread.
        if (country.GetChildren().FirstOrDefault(k => k.Value is null || k.GetChildren().Any()) is { } nested)
            throw new InvalidOperationException($"NameFrequency:{country.Key}:{nested.Key} must be one number, not a section.");
    }
}
