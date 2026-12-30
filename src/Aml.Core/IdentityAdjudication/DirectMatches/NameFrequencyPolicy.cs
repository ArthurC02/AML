using System.ComponentModel;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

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
        Profile.Estimate(name, gender, Settings.DependenceFactor) is { } e ? new(e, Settings.MaxNamesakes) : null;
}

public sealed record NamesakeJudgement(NameEstimate Estimate, int Limit)
{
    public bool Common => Estimate.FullTableName is not null || Estimate.Namesakes > Limit;

    public string Note() => Estimate.FullTableName is not null ? Estimate.Note()
        : DirectMatchWords.WithLimit(Estimate.Note(), Limit);
}

public sealed class NameFrequencyPolicy
{
    private readonly Dictionary<CountryCode, NameFrequencyCountry> countries;

    public NameFrequencyPolicy(IEnumerable<NameFrequencyCountry> countries) => this.countries = countries.ToDictionary(c => c.Profile.Country);

    public static NameFrequencyPolicy Default { get; } = new([new(NameFrequencyProfiles.Taiwan, NameFrequencySettings.TaiwanDefault)]);

    public IReadOnlyCollection<NameFrequencyCountry> Countries => countries.Values;

    public NameFrequencyCountry? For(CountryCode country) => countries.GetValueOrDefault(country);

    public NameFrequencyPolicy With(CountryCode country, NameFrequencySettings settings)
    {
        if (!settings.IsValid) throw new ArgumentException($"{country}: DependenceFactor must lie in 1..1000 and MaxNamesakes be a whole number in 1..1000000.", nameof(settings));
        return countries.TryGetValue(country, out var c)
            ? With(c with { Settings = settings })
            : throw new ArgumentException($"No name statistics profile for {country}.", nameof(country));
    }

    public NameFrequencyPolicy With(NameFrequencyCountry country) =>
        new(countries.Values.Where(c => c.Profile.Country != country.Profile.Country).Append(country));

    public List<NameFrequencyUse> InUse() =>
        [.. Countries.OrderBy(c => c.Profile.Country.Alpha2, StringComparer.Ordinal)
            .Select(c => new NameFrequencyUse(c.Profile.Country.Alpha2, c.Profile.Source, c.Settings.DependenceFactor, c.Settings.MaxNamesakes))];
}

public sealed record NameFrequencyUse(
    [property: Description("國家（ISO 3166-1 alpha-2）")] string Country,
    [property: Description("姓名統計資料檔")] string Source,
    [property: Description("姓與名不獨立的倍數（NameFrequency:<國家>:DependenceFactor）")] double DependenceFactor,
    [property: Description("估計同名同姓人數上限（整數），超過即為常見姓名（NameFrequency:<國家>:MaxNamesakes）")] int MaxNamesakes);
