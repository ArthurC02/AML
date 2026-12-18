using System.Globalization;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

/// <summary>TW: the limit 100 is the user's (2026-12-06); the factor 5 awaits the user (docs/plan/open-questions.md#identity-policy).</summary>
/// <param name="DependenceFactor">TW: surname share × given-name holders underestimate the published full names by a median 2.6 male, 1.0 female, up to 8.1.</param>
public sealed record NameFrequencySettings(double DependenceFactor, int MaxNamesakes)
{
    public const double MinDependenceFactor = 1;
    public const double MaxDependenceFactor = 1_000;
    public const int MinMaxNamesakes = 1;
    public const int MaxMaxNamesakes = 1_000_000;

    public static readonly NameFrequencySettings TaiwanDefault = new(5, 100);

    public bool IsValid => DependenceFactor is >= MinDependenceFactor and <= MaxDependenceFactor && MaxNamesakes is >= MinMaxNamesakes and <= MaxMaxNamesakes;
}

public sealed record NameFrequencyCountry(NameFrequencyProfile Profile, NameFrequencySettings Settings)
{
    /// <summary>Null when the name has no estimate (no reading, or no gender).</summary>
    public NamesakeJudgement? Judge(string name, Gender? gender) =>
        NameFrequency.Estimate(name, gender, Profile, Settings.DependenceFactor) is { } e ? new(e, Settings.MaxNamesakes) : null;
}

/// <summary>A name's estimate held against its country's namesake limit.</summary>
public sealed record NamesakeJudgement(NameEstimate Estimate, int Limit)
{
    public bool Common => Estimate.FullTableName is not null || Estimate.Namesakes > Limit;

    public string Detail() => Estimate.FullTableName is not null ? Estimate.Detail()
        : string.Create(CultureInfo.InvariantCulture, $"{Estimate.Detail()}，上限 {Limit:N0}");
}

/// <summary>A nationality without a profile is outside the direct name and birth match. Travels into the analysis as a value.</summary>
public sealed class NameFrequencyPolicy
{
    private readonly Dictionary<string, NameFrequencyCountry> countries;

    public NameFrequencyPolicy(IEnumerable<NameFrequencyCountry> countries) =>
        this.countries = countries.ToDictionary(c => c.Profile.Country, StringComparer.OrdinalIgnoreCase);

    public static NameFrequencyPolicy Default { get; } = new([new(NameFrequencyProfiles.Taiwan, NameFrequencySettings.TaiwanDefault)]);

    public IReadOnlyCollection<NameFrequencyCountry> Countries => countries.Values;

    public NameFrequencyCountry? For(string country) => countries.GetValueOrDefault(country);

    public NameFrequencyPolicy With(string country, NameFrequencySettings settings) =>
        !settings.IsValid ? throw new ArgumentException($"{country}: DependenceFactor must lie in 1..1000 and MaxNamesakes be a whole number in 1..1000000.", nameof(settings))
        : countries.TryGetValue(country, out var c) ? With(c with { Settings = settings })
        : throw new ArgumentException($"No name statistics profile for {country}.", nameof(country));

    public NameFrequencyPolicy With(NameFrequencyCountry country) =>
        new(countries.Values.Where(c => !string.Equals(c.Profile.Country, country.Profile.Country, StringComparison.OrdinalIgnoreCase)).Append(country));
}
