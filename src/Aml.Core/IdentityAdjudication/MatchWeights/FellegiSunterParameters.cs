using System.Globalization;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

public sealed record FellegiSunterLevel(double M, double U);

internal enum LevelSense { Agrees, Differs, Partial }

public sealed record FellegiSunterParameters
{
    private static readonly Dictionary<string, FellegiSunterLevel> NoLevelsGiven = [];

    public string Version { get; init; } = "";

    public IReadOnlyDictionary<string, FellegiSunterLevel> Levels { get; init; } = NoLevelsGiven;

    public double? NoMatchAtOrBelow { get; init; }

    public double? MatchAtOrAbove { get; init; } = 23.61;

    public bool NameFrequencyAsU { get; init; } = true;

    public int MinimumNegativeGroups { get; init; } = 2;

    public double InformativeNegativeWeight { get; init; } = -1.0;

    public Strength NoMatchBlockingSupport { get; init; } = Strength.Medium;

    public Strength MatchSupportStrength { get; init; } = Strength.High;

    public IReadOnlyList<EvidenceGroup> DiscriminatingGroups { get; init; } =
        [.. Enum.GetValues<EvidenceGroup>().Except(FellegiSunter.PrerequisiteGroups).Except(FellegiSunter.StatedGroups)];

    public IReadOnlyList<IReadOnlyList<EvidenceGroup>> Facts { get; init; } = FellegiSunter.RestatementFamilies;

    public bool SeveralDatesFactor { get; init; } = true;

    public double SeveralDatesUBound { get; init; } = 1 - 1e-6;

    public int NearNameEditDistance { get; init; } = 1;

    public bool FarNameTakesNearWeight { get; init; } = true;

    public static FellegiSunterParameters Default { get; } = new FellegiSunterParameters
    {
        Version = "fs-synthetic-2-t1",
        Levels = new Dictionary<string, FellegiSunterLevel>
        {
            ["DATE_OF_BIRTH:DAY"] = new(0.3263290607270435, 0.003619331488183947),
            ["DATE_OF_BIRTH:YEAR"] = new(0.41332212649716327, 0.02150308707685757),
            ["DOCUMENT:DIFFERENT"] = new(0.5174506828528073, 0.9956803455723542),
            ["GENDER:DIFFERENT"] = new(0.004346926102256262, 0.13647381178206344),
            ["GENDER:EXACT"] = new(0.9954460774166839, 0.8634208030350933),
            ["NAME:EXACT"] = new(0.7840165721761884, 0.2805881848580983),
            ["NAME:PARTIAL_NEAR"] = new(0.13508504143044048, 0.6879447826459745),
            ["STATED_AGE:AGREES"] = new(0.9286775631500743, 0.07900146842878121),
            ["STATED_AGE:DIFFERENT"] = new(0.06983655274888559, 0.920704845814978),
            ["STATED_BIRTH_DATE:DIFFERENT"] = new(0.10304789550072568, 0.9973640856672158),
            ["STATED_GENDER:AGREES"] = new(0.9160545645330536, 0.5909247163973874),
            ["STATED_GENDER:DIFFERENT"] = new(0.08289611752360965, 0.4087315228600894),
        },
    }.Validated();

    public static IReadOnlyList<string> EarlierDefaultVersions { get; } = ["fs-shadow-0.1", "fs-calibration-0.1", "fs-calibration-0.2", "fs-placeholder-0.3", "fs-synthetic-2"];

    public FellegiSunterParameters Validated()
    {
        if (ReferenceEquals(Levels, NoLevelsGiven)) return (this with { Levels = Default.Levels }).Validated();
        if (string.IsNullOrWhiteSpace(Version)) throw new InvalidOperationException("The Fellegi-Sunter parameter set has no version.");
        if (Levels is null) throw new InvalidOperationException("The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.");
        foreach (var (level, p) in Levels) ValidateLevel(level, p);
        ValidateFarName();
        ValidateThresholds();
        if (!Enum.IsDefined(NoMatchBlockingSupport) || NoMatchBlockingSupport > Strength.High)
            throw new InvalidOperationException($"NoMatchBlockingSupport must be NONE, LOW, MEDIUM or HIGH (strong support always blocks a NO_MATCH), not {Code(NoMatchBlockingSupport)}.");
        if (MatchSupportStrength is not (Strength.High or Strength.Unique))
            throw new InvalidOperationException($"MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not {Code(MatchSupportStrength)}.");
        if (DiscriminatingGroups is null || DiscriminatingGroups.Count == 0)
            throw new InvalidOperationException("DiscriminatingGroups must name at least one evidence group.");
        foreach (var g in DiscriminatingGroups) ValidateDiscriminatingGroup(g);
        ValidateFacts();
        if (!(SeveralDatesUBound is > 0 and < 1))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"SeveralDatesUBound must be in (0, 1), not {SeveralDatesUBound}."));
        if (NearNameEditDistance is < 0 or > 2)
            throw new InvalidOperationException($"NearNameEditDistance must be from 0 to 2, not {NearNameEditDistance}.");
        return this;
    }

    private static void ValidateLevel(string level, FellegiSunterLevel? p)
    {
        if (!FellegiSunter.AllLevels.Contains(level))
            throw new InvalidOperationException($"'{level}' is not a Fellegi-Sunter level; the levels are {string.Join(", ", FellegiSunter.AllLevels)}.");
        if (p is null)
            throw new InvalidOperationException($"Fellegi-Sunter level {level} is null; give {{ \"m\": ..., \"u\": ... }}.");
        if (!(p.M is > 0 and < 1) || !(p.U is > 0 and < 1))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Fellegi-Sunter level {level}: m and u must each be in (0, 1), not m {p.M}, u {p.U}."));
        var sense = FellegiSunter.Senses[level];
        if ((sense == LevelSense.Agrees && p.M < p.U) || (sense == LevelSense.Differs && p.M > p.U))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Fellegi-Sunter level {level} states {(sense == LevelSense.Agrees ? "an agreement and may not weigh against a match (m below u)" : "a difference and may not weigh toward a match (m above u)")}, not m {p.M}, u {p.U}."));
    }

    private void ValidateFarName()
    {
        var near = Levels.GetValueOrDefault(FellegiSunter.NameNear);
        if (Levels.TryGetValue(FellegiSunter.NameFar, out var far)
            && FellegiSunter.AgreementWeight(far.M, far.U) > (near is null ? 0 : FellegiSunter.AgreementWeight(near.M, near.U)))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Fellegi-Sunter level {FellegiSunter.NameFar} may not weigh more toward a match than {FellegiSunter.NameNear} (a farther name is no better agreement), not m {far.M}, u {far.U} beside {(near is null ? $"{FellegiSunter.NameNear} not given (weight 0)" : string.Create(CultureInfo.InvariantCulture, $"m {near.M}, u {near.U}"))}."));
    }

    private void ValidateThresholds()
    {
        Finite(nameof(NoMatchAtOrBelow), NoMatchAtOrBelow);
        Finite(nameof(MatchAtOrAbove), MatchAtOrAbove);
        Finite(nameof(InformativeNegativeWeight), InformativeNegativeWeight);
        if (NoMatchAtOrBelow is { } low && !(low < 0))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"NoMatchAtOrBelow must be below 0 (a NO_MATCH needs weight against), not {low}."));
        if (MatchAtOrAbove is { } high && !(high > 0))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"MatchAtOrAbove must be above 0 (a MATCH needs weight for), not {high}."));
        if (Levels.Count == 0 && (NoMatchAtOrBelow is not null || MatchAtOrAbove is not null))
            throw new InvalidOperationException("A Fellegi-Sunter parameter set with a threshold needs at least one level: with every level unweighted the rule would be its guards alone.");
        if (MinimumNegativeGroups < 2)
            throw new InvalidOperationException($"MinimumNegativeGroups must be at least 2 (the name alone never concludes), not {MinimumNegativeGroups}.");
        if (!(InformativeNegativeWeight < 0))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"InformativeNegativeWeight must be below 0, not {InformativeNegativeWeight}."));
    }

    private static void ValidateDiscriminatingGroup(EvidenceGroup g)
    {
        Defined(nameof(DiscriminatingGroups), g);
        if (FellegiSunter.PrerequisiteGroups.Contains(g))
            throw new InvalidOperationException($"DiscriminatingGroups cannot hold {Code(g)}: the name, gender and nationality alone never conclude.");
        if (FellegiSunter.StatedGroups.Contains(g))
            throw new InvalidOperationException($"DiscriminatingGroups cannot hold {Code(g)}: what news states is supplementary and never concludes a MATCH.");
    }

    private void ValidateFacts()
    {
        var families = FellegiSunter.RestatementFamilies;
        static bool Holds(IReadOnlyList<EvidenceGroup>? fact, IReadOnlyList<EvidenceGroup> family) =>
            fact is not null && fact.Count == family.Count && fact[0] == family[0] && family.All(fact.Contains);
        if (Facts is null || Facts.Count != families.Count || !families.All(family => Facts.Count(f => Holds(f, family)) == 1))
            throw new InvalidOperationException("Facts must hold exactly one fact per family, gender [GENDER, STATED_GENDER] and birth "
                + "[DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE], each with all of its groups and no other, the structured group first; "
                + "only the order of the stated groups may change.");
    }

    private static string Code<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? EnumCodes.Code(value) : value.ToString();

    private static void Defined(string name, EvidenceGroup g)
    {
        if (!Enum.IsDefined(g)) throw new InvalidOperationException($"{name}: {g} is not an evidence group.");
    }

    private static void Finite(string name, double? value)
    {
        if (value is { } v && !double.IsFinite(v))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"{name} must be a finite number, not {v}."));
    }
}
