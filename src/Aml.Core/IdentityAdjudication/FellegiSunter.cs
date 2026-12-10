using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication;

public sealed record MatchWeightTerm(
    [property: Description("證據群組與層級（GROUP:LEVEL）")] string Level,
    [property: Description("同一人在此層級的比例（m）；參數集未給此層級時為 null，權重 0（未計權重）")] double? M,
    [property: Description("不同人在此層級的比例（u）；出生日期層級已乘以名單出生日期個數；未計權重時為 null")] double? U,
    [property: Description("權重 log2(m/u)，單位 bit；表示相符的層級最低為 0（執行時代入的 u 高於 m 時）；未計權重時為 0")] double Weight,
    [property: Description("u 的來源：姓名相同（NAME:EXACT）而客戶國籍有姓名統計時為 NAME_STATISTICS:<國家>（該姓名在人口中的比例）；取自參數集時為 null")] string? USource = null,
    [property: Description("此項重述同一事實已比對的群組（例如新聞所載性別重述 GENDER），不計權重（0）；其他為 null")] string? Restates = null,
    [property: Description("參數集未給此層級而借用的層級：NAME:PARTIAL_FAR 借用 NAME:PARTIAL_NEAR 的 m 與 u（較遠的姓名不會比較近的姓名更不利於排除）；其他為 null")] string? ParametersFrom = null);

/// <summary>A sum of the terms' weights (log2 ratios, an agreement's never below 0), never a probability.</summary>
public sealed record MatchWeight(
    [property: Description("參數集版本")] string ParameterVersion,
    [property: Description("各項權重的總和（bit）；不是機率")] double Total,
    [property: Description("每個比對到的證據群組一項，依證據群組順序；重述同一事實的項目列出但不計")] IReadOnlyList<MatchWeightTerm> Terms);

public sealed record FellegiSunterLevel(double M, double U);

/// <summary>A partial level may honestly weigh either way.</summary>
internal enum LevelSense { Agrees, Differs, Partial }

/// <summary>A supplied <see cref="Levels"/> table replaces the default's whole table; each initial value equals the embedded file's (a test keeps them equal).</summary>
public sealed record FellegiSunterParameters
{
    // A levels table the file does not give: Validated puts the default set's table in its place.
    private static readonly Dictionary<string, FellegiSunterLevel> NoLevelsGiven = [];

    public string Version { get; init; } = "";

    /// <summary>A level left out weighs 0 and is listed as unweighted.</summary>
    public IReadOnlyDictionary<string, FellegiSunterLevel> Levels { get; init; } = NoLevelsGiven;

    /// <summary>Null in the default set: copies of one report about a namesake can pass the one-document guard.</summary>
    public double? NoMatchAtOrBelow { get; init; }

    public double? MatchAtOrAbove { get; init; } = 23.61;

    public bool NameFrequencyAsU { get; init; } = true;

    /// <summary>At least 2, so the name alone never concludes.</summary>
    public int MinimumNegativeGroups { get; init; } = 2;

    /// <summary>Below 0, so a zero-information term never counts.</summary>
    public double InformativeNegativeWeight { get; init; } = -1.0;

    /// <summary>At most HIGH, so strong support always blocks a NO_MATCH.</summary>
    public Strength NoMatchBlockingSupport { get; init; } = Strength.Medium;

    /// <summary>HIGH or UNIQUE only (direct evidence first).</summary>
    public Strength MatchSupportStrength { get; init; } = Strength.High;

    /// <summary>Never the name, gender or nationality, which alone never conclude, nor what news states, which is supplementary.</summary>
    public IReadOnlyList<EvidenceGroup> DiscriminatingGroups { get; init; } =
        [.. Enum.GetValues<EvidenceGroup>().Except(FellegiSunter.PrerequisiteGroups).Except(FellegiSunter.StatedGroups)];

    /// <summary>Within a fact the first group giving a level stands for it; the others restate it (weight 0). Only the stated groups may be reordered.</summary>
    public IReadOnlyList<IReadOnlyList<EvidenceGroup>> Facts { get; init; } = FellegiSunter.RestatementFamilies;

    /// <summary>Agreeing with one of k Profile DOBs is k times as likely by chance, so a DATE_OF_BIRTH u is multiplied by k.</summary>
    public bool SeveralDatesFactor { get; init; } = true;

    /// <summary>Caps k·u below 1; the u used is never below the set's u.</summary>
    public double SeveralDatesUBound { get; init; } = 1 - 1e-6;

    public int NearNameEditDistance { get; init; } = 1;

    /// <summary>A farther name is never weaker evidence against than a nearer one: an unparameterised far name borrows the near name's term.</summary>
    public bool FarNameTakesNearWeight { get; init; } = true;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new ExactCode<Strength>(), new ExactCode<EvidenceGroup>() },
    };

    // One exact code a value (MEDIUM, DATE_OF_BIRTH): no number, no other casing, no comma-separated list.
    private sealed class ExactCode<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException();
            foreach (var v in Enum.GetValues<T>())
                if (reader.ValueTextEquals(EnumCodes.Code(v))) return v;
            throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(EnumCodes.Code(value));
    }

    /// <summary>The trained set fs-synthetic-2 (tools/Aml.MatchEval/FS-SYNTHETIC-2.md) with MATCH at 23.61 and no lower threshold.</summary>
    public static FellegiSunterParameters Default { get; } = FromJson(EmbeddedTables.Text("fs-synthetic-2-t1.json"));

    /// <summary>Stored results may name these, so a supplied set may not; a new embedded default adds its predecessor here.</summary>
    public static IReadOnlyList<string> EarlierDefaultVersions { get; } = ["fs-shadow-0.1", "fs-calibration-0.1", "fs-calibration-0.2", "fs-placeholder-0.3", "fs-synthetic-2"];

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static FellegiSunterParameters FromJson(string json)
    {
        FellegiSunterParameters? read;
        try
        {
            read = JsonSerializer.Deserialize<FellegiSunterParameters>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Not a Fellegi-Sunter parameter set: {ex.Message}", ex);
        }
        return (read ?? throw new InvalidOperationException("Not a Fellegi-Sunter parameter set: the file is empty.")).Validated();
    }

    /// <summary>A set without a levels table takes the default's whole table, never a merge; a table given empty stays empty.</summary>
    public FellegiSunterParameters Validated()
    {
        if (ReferenceEquals(Levels, NoLevelsGiven)) return (this with { Levels = Default.Levels }).Validated();
        if (string.IsNullOrWhiteSpace(Version)) throw new InvalidOperationException("The Fellegi-Sunter parameter set has no version.");
        if (Levels is null) throw new InvalidOperationException("The Fellegi-Sunter parameter set has no levels: 'levels' is null; give an object of GROUP:LEVEL to { m, u }.");
        foreach (var (level, p) in Levels)
        {
            if (!FellegiSunter.AllLevels.Contains(level))
                throw new InvalidOperationException($"'{level}' is not a Fellegi-Sunter level; the levels are {string.Join(", ", FellegiSunter.AllLevels)}.");
            if (p is null)
                throw new InvalidOperationException($"Fellegi-Sunter level {level} is null; give {{ \"m\": ..., \"u\": ... }}.");
            // The comparisons fail for NaN; the bounds keep out both infinities.
            if (!(p.M is > 0 and < 1) || !(p.U is > 0 and < 1))
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                    $"Fellegi-Sunter level {level}: m and u must each be in (0, 1), not m {p.M}, u {p.U}."));
            var sense = FellegiSunter.Senses[level];
            if ((sense == LevelSense.Agrees && p.M < p.U) || (sense == LevelSense.Differs && p.M > p.U))
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                    $"Fellegi-Sunter level {level} states {(sense == LevelSense.Agrees ? "an agreement and may not weigh against a match (m below u)" : "a difference and may not weigh toward a match (m above u)")}, not m {p.M}, u {p.U}."));
        }
        var near = Levels.GetValueOrDefault(FellegiSunter.NameNear);
        if (Levels.TryGetValue(FellegiSunter.NameFar, out var far)
            && FellegiSunter.AgreementWeight(far.M, far.U) > (near is null ? 0 : FellegiSunter.AgreementWeight(near.M, near.U)))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"Fellegi-Sunter level {FellegiSunter.NameFar} may not weigh more toward a match than {FellegiSunter.NameNear} (a farther name is no better agreement), not m {far.M}, u {far.U} beside {(near is null ? $"{FellegiSunter.NameNear} not given (weight 0)" : string.Create(CultureInfo.InvariantCulture, $"m {near.M}, u {near.U}"))}."));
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
        if (!Enum.IsDefined(NoMatchBlockingSupport) || NoMatchBlockingSupport > Strength.High)
            throw new InvalidOperationException($"NoMatchBlockingSupport must be NONE, LOW, MEDIUM or HIGH (strong support always blocks a NO_MATCH), not {Code(NoMatchBlockingSupport)}.");
        if (MatchSupportStrength is not (Strength.High or Strength.Unique))
            throw new InvalidOperationException($"MatchSupportStrength must be HIGH or UNIQUE (a MATCH needs direct evidence), not {Code(MatchSupportStrength)}.");
        if (DiscriminatingGroups is null || DiscriminatingGroups.Count == 0)
            throw new InvalidOperationException("DiscriminatingGroups must name at least one evidence group.");
        foreach (var g in DiscriminatingGroups)
        {
            Defined(nameof(DiscriminatingGroups), g);
            if (FellegiSunter.PrerequisiteGroups.Contains(g))
                throw new InvalidOperationException($"DiscriminatingGroups cannot hold {Code(g)}: the name, gender and nationality alone never conclude.");
            if (FellegiSunter.StatedGroups.Contains(g))
                throw new InvalidOperationException($"DiscriminatingGroups cannot hold {Code(g)}: what news states is supplementary and never concludes a MATCH.");
        }
        var families = FellegiSunter.RestatementFamilies;
        static bool Holds(IReadOnlyList<EvidenceGroup>? fact, IReadOnlyList<EvidenceGroup> family) =>
            fact is not null && fact.Count == family.Count && fact[0] == family[0] && family.All(fact.Contains);
        if (Facts is null || Facts.Count != families.Count || !families.All(family => Facts.Count(f => Holds(f, family)) == 1))
            throw new InvalidOperationException("Facts must hold exactly one fact per family, gender [GENDER, STATED_GENDER] and birth "
                + "[DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE], each with all of its groups and no other, the structured group first; "
                + "only the order of the stated groups may change.");
        if (!(SeveralDatesUBound is > 0 and < 1))
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"SeveralDatesUBound must be in (0, 1), not {SeveralDatesUBound}."));
        if (NearNameEditDistance is < 0 or > 2)
            throw new InvalidOperationException($"NearNameEditDistance must be from 0 to 2, not {NearNameEditDistance}.");
        return this;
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

/// <summary>docs/domain/identity-rules.md#match-weight; every number is in <see cref="FellegiSunterParameters"/>.</summary>
public static class FellegiSunter
{
    private static readonly string[] SupportStrengths = ["SUPPORT_LOW", "SUPPORT_MEDIUM", "SUPPORT_HIGH", "SUPPORT_UNIQUE"];

    private static readonly EvidenceGroup[] SupportGroups =
        [EvidenceGroup.OtherIdentifier, EvidenceGroup.Employment, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation, EvidenceGroup.Address, EvidenceGroup.EntityIdentifier];

    /// <summary>Every level with what it states; a supplied set may not weigh an agreement against a match nor a difference toward one.</summary>
    internal static readonly IReadOnlyDictionary<string, LevelSense> Senses = new (string Level, LevelSense Sense)[]
    {
        ("NAME:EXACT", LevelSense.Agrees), ("NAME:PARTIAL_READING", LevelSense.Partial), ("NAME:PARTIAL_NEAR", LevelSense.Partial),
        ("NAME:PARTIAL_FAR", LevelSense.Partial), ("NAME:NATIVE_CONFLICT", LevelSense.Differs),
        ("GENDER:EXACT", LevelSense.Agrees), ("GENDER:DIFFERENT", LevelSense.Differs),
        ("NATIONALITY:EXACT", LevelSense.Agrees), ("NATIONALITY:DIFFERENT", LevelSense.Differs),
        ("DATE_OF_BIRTH:DAY", LevelSense.Agrees), ("DATE_OF_BIRTH:MONTH", LevelSense.Agrees), ("DATE_OF_BIRTH:YEAR", LevelSense.Agrees),
        ("DATE_OF_BIRTH:WITHIN_TOLERANCE", LevelSense.Partial),
        ("DOCUMENT:AGREES", LevelSense.Agrees), ("DOCUMENT:DIFFERENT", LevelSense.Differs),
        ("STATED_GENDER:AGREES", LevelSense.Agrees), ("STATED_GENDER:DIFFERENT", LevelSense.Differs),
        ("STATED_AGE:AGREES", LevelSense.Agrees), ("STATED_AGE:DIFFERENT", LevelSense.Differs),
        ("STATED_BIRTH_DATE:AGREES", LevelSense.Agrees), ("STATED_BIRTH_DATE:DIFFERENT", LevelSense.Differs),
        ("TEMPORAL_ROLE:AGE_IMPLAUSIBLE", LevelSense.Differs),
    }.Concat(SupportGroups.SelectMany(g => SupportStrengths.Select(s => (Level: $"{EnumCodes.Code(g)}:{s}", Sense: LevelSense.Agrees))))
        .ToDictionary(x => x.Level, x => x.Sense, StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> AllLevels = Senses.Keys.ToHashSet(StringComparer.Ordinal);

    public static readonly IReadOnlySet<EvidenceGroup> PrerequisiteGroups = new HashSet<EvidenceGroup> { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality };

    public static readonly IReadOnlySet<EvidenceGroup> StatedGroups = new HashSet<EvidenceGroup> { EvidenceGroup.StatedGender, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate };

    /// <summary>The structured group first; a set's <see cref="FellegiSunterParameters.Facts"/> may only reorder the stated groups after it.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<EvidenceGroup>> RestatementFamilies =
    [
        [EvidenceGroup.Gender, EvidenceGroup.StatedGender],
        [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedAge],
    ];

    internal static EvidenceGroup GroupOf(string level) => EnumCodes.ParseCode<EvidenceGroup>(level[..level.IndexOf(':', StringComparison.Ordinal)]);

    public const string NameNear = "NAME:PARTIAL_NEAR";
    public const string NameFar = "NAME:PARTIAL_FAR";

    public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, FellegiSunterParameters? parameters = null) =>
        [.. Classified(evidence, s, p, parameters ?? FellegiSunterParameters.Default).Where(x => x.Restates is null).Select(x => x.Level)];

    public const string NameExact = "NAME:EXACT";
    public const string NameStatisticsSource = "NAME_STATISTICS";

    public static MatchWeight Weigh(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, FellegiSunterParameters? parameters = null,
        NameFrequencyPolicy? nameFrequency = null)
    {
        var set = parameters ?? FellegiSunterParameters.Default;
        var profileDobCount = Math.Max(1, EvidenceBuilder.ProfileDatesOfBirth(p).Count);
        var terms = Classified(evidence, s, p, set).Select(x => Term(x.Level, x.Restates, set, profileDobCount,
            () => set.NameFrequencyAsU ? NameFrequencyU(s, p, nameFrequency) : null)).ToList();
        return new MatchWeight(set.Version, terms.Sum(t => t.Weight), terms);
    }

    /// <summary>NAME:EXACT's u: the agreeing name's share of the population, at least one namesake.</summary>
    public static (double U, string Source)? NameFrequencyU(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy? nameFrequency = null) =>
        DirectNameBirthMatch.NameEstimateOf(s, p, nameFrequency ?? NameFrequencyPolicy.Default) is var (estimate, country)
            ? (Math.Max(1, estimate.Namesakes) / country.Profile.Population, $"{NameStatisticsSource}:{country.Profile.Country}")
            : null;

    private static MatchWeightTerm Term(string level, string? restates, FellegiSunterParameters set, int profileDobCount, Func<(double U, string Source)?> nameU)
    {
        if (restates is not null) return new(level, null, null, 0, Restates: restates);
        if (!set.Levels.TryGetValue(level, out var p))
            return level == NameFar && set.FarNameTakesNearWeight && set.Levels.TryGetValue(NameNear, out var near) && near.M < near.U
                ? new(level, near.M, near.U, Weight(level, near.M, near.U), ParametersFrom: NameNear)
                : new(level, null, null, 0);
        if (level == NameExact && nameU() is var (share, source)) return new(level, p.M, share, Weight(level, p.M, share), source);
        // One comparable date keeps the configured u exactly; only the product for several dates is bounded.
        var u = set.SeveralDatesFactor && level.StartsWith("DATE_OF_BIRTH:", StringComparison.Ordinal) && profileDobCount > 1
            ? Math.Max(p.U, Math.Min(p.U * profileDobCount, set.SeveralDatesUBound)) : p.U;
        return new(level, p.M, u, Weight(level, p.M, u));
    }

    // An agreement never weighs below 0: Validated checks the set's u, but the name statistics and several dates can put in a
    // larger one (identity-rules.md#safe-bounds-of-the-parameter-set).
    private static double Weight(string level, double m, double u) =>
        Senses[level] == LevelSense.Agrees ? Math.Max(0, AgreementWeight(m, u)) : AgreementWeight(m, u);

    private static List<(string Level, string? Restates)> Classified(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p,
        FellegiSunterParameters set)
    {
        var levels = evidence.Values.OrderBy(e => e.Group)
            .Select(e => (e.Group, Level: LevelOf(e, () => NameComparison.LowestEditDistance(s.Names, p.Names), set)))
            .Where(x => x.Level is not null).ToList();
        string? Restates(EvidenceGroup g)
        {
            foreach (var x in set.Facts.FirstOrDefault(f => f.Contains(g)) ?? [])
            {
                if (x == g) return null;
                if (levels.Any(l => l.Group == x)) return EnumCodes.Code(x);
            }
            return null;
        }
        return [.. levels.Select(x => (x.Level!, Restates(x.Group)))];
    }

    /// <param name="nameDistance">Asked only for a PARTIAL name.</param>
    internal static string? LevelOf(Evidence e, Func<int?> nameDistance, FellegiSunterParameters? parameters = null)
    {
        var group = EnumCodes.Code(e.Group);
        var level = e.Group switch
        {
            EvidenceGroup.Name => NameLevel(e, nameDistance, (parameters ?? FellegiSunterParameters.Default).NearNameEditDistance),
            EvidenceGroup.Gender or EvidenceGroup.Nationality => e.Status switch { ComparisonStatus.Exact => "EXACT", ComparisonStatus.Conflict => "DIFFERENT", _ => null },
            // A DOB conflict is the gate's, and calendar-pattern or scattered DOBs are uncertain: no term.
            EvidenceGroup.DateOfBirth when e.IsSupport => e.Detail == ReasonCodes.DobAgreesWithinTolerance ? "WITHIN_TOLERANCE"
                : e.Strength switch { Strength.High => "DAY", Strength.Medium => "MONTH", Strength.Low => "YEAR", _ => null },
            EvidenceGroup.Document or EvidenceGroup.StatedBirthDate => e.Direction switch { Direction.Support => "AGREES", Direction.Conflict => "DIFFERENT", _ => null },
            // Agreeing news is neutral EXACT (the stated values never support); a news value beside an agreeing Profile field is UNCERTAIN: no term.
            EvidenceGroup.StatedGender or EvidenceGroup.StatedAge => e.Status switch { ComparisonStatus.Exact => "AGREES", ComparisonStatus.Conflict => "DIFFERENT", _ => null },
            EvidenceGroup.TemporalRole => e.Detail == ReasonCodes.AgeImplausibleAtDocument ? "AGE_IMPLAUSIBLE" : null,
            _ when e.IsSupport && e.Strength > Strength.None => SupportStrengths[(int)e.Strength - 1],
            _ => null,
        };
        return level is null ? null : $"{group}:{level}";
    }

    // A native-name conflict outranks the status; a name across scripts, or missing, gives no term.
    private static string? NameLevel(Evidence e, Func<int?> nameDistance, int near) =>
        NativeNames.In(e) ? "NATIVE_CONFLICT"
        : e.Status == ComparisonStatus.Exact ? "EXACT"
        : e.Status != ComparisonStatus.Partial || e.Detail == NameComparison.NotComparableCrossScript ? null
        : e.Detail == Findings.RomanizationVariant ? "PARTIAL_READING"
        : nameDistance() is not { } distance ? null : distance <= near ? "PARTIAL_NEAR" : "PARTIAL_FAR";

    // A difference of logs, not the log of a quotient: finite for every m and u in (0, 1), the smallest subnormal included.
    internal static double AgreementWeight(double m, double u) => Math.Log2(m) - Math.Log2(u);
}
