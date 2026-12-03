namespace Aml.Core.NameStatistics;

/// <summary>
/// The two judgement numbers of one country's common-name guard: volatile parameters, set by configuration
/// (NameFrequency:&lt;CC&gt;:DependenceFactor and :MaxNamesakes). The TW defaults, 5 and 100, are the requester's, awaiting the user.
/// </summary>
/// <param name="DependenceFactor">Multiplies surname share × given-name holders (TW: they underestimate the published full names by a median 2.6 male, 1.0 female, up to 8.1); 1 to 1,000.</param>
/// <param name="MaxNamesakes">More estimated namesakes than this, a whole number, is a common name (TW: 100, about 1% of such MATCHes the wrong person at worst); 1 to 1,000,000.</param>
public sealed record NameFrequencySettings(double DependenceFactor, int MaxNamesakes)
{
    public const double MinDependenceFactor = 1;
    public const double MaxDependenceFactor = 1_000;
    public const int MinMaxNamesakes = 1;
    public const int MaxMaxNamesakes = 1_000_000;

    public static readonly NameFrequencySettings TaiwanDefault = new(5, 100);

    public bool IsValid => DependenceFactor is >= MinDependenceFactor and <= MaxDependenceFactor && MaxNamesakes is >= MinMaxNamesakes and <= MaxMaxNamesakes;
}

/// <summary>A country the guard can estimate: its statistics and the numbers in force for it.</summary>
public sealed record NameFrequencyCountry(NameFrequencyProfile Profile, NameFrequencySettings Settings);

/// <summary>
/// The registry the direct name and birth match asks "is there a profile for this nationality?". A country without one
/// is outside the rule. It travels into the analysis as a value (CaseAnalyzer.Analyze), as the stage readers do. Country
/// codes match whatever their case (tw is TW).
/// </summary>
public sealed class NameFrequencyPolicy
{
    private readonly Dictionary<string, NameFrequencyCountry> countries;

    public NameFrequencyPolicy(IEnumerable<NameFrequencyCountry> countries) =>
        this.countries = countries.ToDictionary(c => c.Profile.Country, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every country with statistics, at its default numbers: TW only.</summary>
    public static NameFrequencyPolicy Default { get; } = new([new(NameFrequencyProfiles.Taiwan, NameFrequencySettings.TaiwanDefault)]);

    public IReadOnlyCollection<NameFrequencyCountry> Countries => countries.Values;

    public NameFrequencyCountry? For(string country) => countries.GetValueOrDefault(country);

    /// <summary>The same policy with a country's numbers replaced; numbers out of range or a country without a profile are an error.</summary>
    public NameFrequencyPolicy With(string country, NameFrequencySettings settings) =>
        !settings.IsValid ? throw new ArgumentException($"{country}: DependenceFactor must lie in 1..1000 and MaxNamesakes be a whole number in 1..1000000.", nameof(settings))
        : countries.TryGetValue(country, out var c) ? With(c with { Settings = settings })
        : throw new ArgumentException($"No name statistics profile for {country}.", nameof(country));

    /// <summary>The same policy with a country added or replaced.</summary>
    public NameFrequencyPolicy With(NameFrequencyCountry country) =>
        new(countries.Values.Where(c => !string.Equals(c.Profile.Country, country.Profile.Country, StringComparison.OrdinalIgnoreCase)).Append(country));
}
