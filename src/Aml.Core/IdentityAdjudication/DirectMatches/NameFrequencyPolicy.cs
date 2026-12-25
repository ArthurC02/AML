using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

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
    public NamesakeJudgement? Judge(string name, Gender? gender) =>
        NameFrequency.Estimate(name, gender, Profile, Settings.DependenceFactor) is { } e ? new(e, Settings.MaxNamesakes) : null;
}

public sealed record NamesakeJudgement(NameEstimate Estimate, int Limit)
{
    public bool Common => Estimate.FullTableName is not null || Estimate.Namesakes > Limit;

    public string Note() => Estimate.FullTableName is not null ? Estimate.Note()
        : DirectMatchWords.WithLimit(Estimate.Note(), Limit);
}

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
