using System.Globalization;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Api.IdentityAdjudication;

internal static class NameFrequencyConfiguration
{
    public static NameFrequencyPolicy Read(IConfiguration configuration)
    {
        var nameFrequency = NameFrequencyPolicy.Default;
        var nameFrequencySection = configuration.GetSection("NameFrequency");
        if (nameFrequencySection.Value is { Length: > 0 } scalar)
            throw new InvalidOperationException($"NameFrequency must hold one section per country (NameFrequency:<CC>:DependenceFactor, NameFrequency:<CC>:MaxNamesakes), not the value '{scalar}'.");
        foreach (var country in nameFrequencySection.GetChildren())
        {
            var known = Known(country, nameFrequency);
            nameFrequency = nameFrequency.With(known.Profile.Country, CountrySettings(country, known.Settings));
        }
        return nameFrequency;
    }

    private static NameFrequencyCountry Known(IConfigurationSection country, NameFrequencyPolicy nameFrequency) =>
        CountryCode.Of(country.Key.ToUpperInvariant()) is { } code && nameFrequency.For(code) is { } known ? known : throw new InvalidOperationException(
            $"NameFrequency:{country.Key} has no name statistics profile; countries with one: {string.Join(", ", nameFrequency.Countries.Select(c => c.Profile.Country))}.");

    private static readonly string[] Keys = [nameof(NameFrequencySettings.DependenceFactor), nameof(NameFrequencySettings.MaxNamesakes)];

    private static NameFrequencySettings CountrySettings(IConfigurationSection country, NameFrequencySettings known)
    {
        RequireSettingsOnly(country);
        return new NameFrequencySettings(DependenceFactor(country) ?? known.DependenceFactor, MaxNamesakes(country) ?? known.MaxNamesakes);
    }

    private static double? DependenceFactor(IConfigurationSection country)
    {
        if (country[Keys[0]] is not { } raw) return null;
        return double.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var factor)
            && factor is >= NameFrequencySettings.MinDependenceFactor and <= NameFrequencySettings.MaxDependenceFactor ? factor
            : throw new InvalidOperationException($"NameFrequency:{country.Key}:{Keys[0]} must be a number in 1..1000, not '{raw}'.");
    }

    private static int? MaxNamesakes(IConfigurationSection country)
    {
        if (country[Keys[1]] is not { } raw) return null;
        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var limit)
            && limit is >= NameFrequencySettings.MinMaxNamesakes and <= NameFrequencySettings.MaxMaxNamesakes ? limit
            : throw new InvalidOperationException($"NameFrequency:{country.Key}:{Keys[1]} must be a whole number in 1..1000000, not '{raw}'.");
    }

    private static void RequireSettingsOnly(IConfigurationSection country)
    {
        if (country.Value is { Length: > 0 } value)
            throw new InvalidOperationException($"NameFrequency:{country.Key} must hold {string.Join(" and ", Keys)}, not the value '{value}'.");
        if (country.GetChildren().FirstOrDefault(k => !Keys.Contains(k.Key, StringComparer.OrdinalIgnoreCase)) is { } unknown)
            throw new InvalidOperationException($"NameFrequency:{country.Key}:{unknown.Key} is not a setting; the settings are {string.Join(" and ", Keys)}.");
        if (country.GetChildren().FirstOrDefault(k => k.Value is null || k.GetChildren().Any()) is { } nested)
            throw new InvalidOperationException($"NameFrequency:{country.Key}:{nested.Key} must be one number, not a section.");
    }
}
