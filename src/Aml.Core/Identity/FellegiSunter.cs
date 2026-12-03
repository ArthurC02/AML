using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.Codes;
using Aml.Core.NameStatistics;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>One group's term: its level (GROUP:LEVEL), the m and u the parameter set gives it and log2(m/u).</summary>
public sealed record MatchWeightTerm(
    [property: Description("證據群組與層級（GROUP:LEVEL）")] string Level,
    [property: Description("同一人在此層級的比例（m）；參數集未給此層級時為 null，權重 0（未計權重）")] double? M,
    [property: Description("不同人在此層級的比例（u）；出生日期層級已乘以名單出生日期個數；未計權重時為 null")] double? U,
    [property: Description("權重 log2(m/u)，單位 bit；未計權重時為 0")] double Weight,
    [property: Description("u 的來源：姓名相同（NAME:EXACT）而客戶國籍有姓名統計時為 NAME_STATISTICS:<國家>（該姓名在人口中的比例）；取自參數集時為 null")] string? USource = null,
    [property: Description("此項重述同一事實已比對的群組（例如新聞所載性別重述 GENDER），不計權重（0）；其他為 null")] string? Restates = null,
    [property: Description("參數集未給此層級而借用的層級：NAME:PARTIAL_FAR 借用 NAME:PARTIAL_NEAR 的 m 與 u（較遠的姓名不會比較近的姓名更不利於排除）；其他為 null")] string? ParametersFrom = null);

/// <summary>The Fellegi-Sunter match weight of one pair: a sum of log2 ratios, never a probability.</summary>
public sealed record MatchWeight(
    [property: Description("參數集版本")] string ParameterVersion,
    [property: Description("各項權重的總和（bit）；不是機率")] double Total,
    [property: Description("每個比對到的證據群組一項，依證據群組順序；重述同一事實的項目列出但不計")] IReadOnlyList<MatchWeightTerm> Terms);

/// <summary>m and u of one level.</summary>
public sealed record FellegiSunterLevel(double M, double U);

/// <summary>
/// The match weight's parameter set (identity-adjudication.md#calibration-weight): every number and policy list the weight
/// and its two rules read, apart from the logic. Versioned and replaceable: the default is embedded (<see cref="Default"/>,
/// the trained fs-synthetic-2), a file replaces it at startup (Identity:FellegiSunterParameters). A field the file leaves
/// out keeps the default set's value; a <see cref="Levels"/> table it gives replaces the default's whole table. Each
/// initial value below is the default set's value (the embedded file writes every field; a test keeps them equal).
/// </summary>
public sealed record FellegiSunterParameters
{
    // Stands for a levels table the file does not give: FromJson puts the default set's table in its place.
    private static readonly Dictionary<string, FellegiSunterLevel> NoLevelsGiven = [];

    public string Version { get; init; } = "";

    /// <summary>m and u per level key (<see cref="FellegiSunter.AllLevels"/>); a level left out weighs 0 and is listed as unweighted.</summary>
    public IReadOnlyDictionary<string, FellegiSunterLevel> Levels { get; init; } = NoLevelsGiven;

    /// <summary>The weight at or below which the guarded rule concludes NO_MATCH; null: the weight decides nothing.</summary>
    public double? NoMatchAtOrBelow { get; init; }

    /// <summary>The weight at or above which the guarded rule concludes MATCH (FS_WEIGHT_MATCH); null: the weight concludes no MATCH.</summary>
    public double? MatchAtOrAbove { get; init; }

    /// <summary>NAME:EXACT takes as u the name's share of the population where the customer's nationality has name
    /// statistics (<see cref="FellegiSunter.NameFrequencyU"/>), else the set's u; false: always the set's u.</summary>
    public bool NameFrequencyAsU { get; init; } = true;

    /// <summary>The fewest groups whose own term is informative negative for the weight to conclude; at least 2, so the name alone never concludes.</summary>
    public int MinimumNegativeGroups { get; init; } = 2;

    /// <summary>A term at or below this weight (bit) is informative negative; below 0, so a zero-information term never counts.</summary>
    public double InformativeNegativeWeight { get; init; } = -1.0;

    /// <summary>Support at this strength or stronger, in any group, blocks a NO_MATCH by the weight; at most HIGH, so strong support always blocks.</summary>
    public Strength NoMatchBlockingSupport { get; init; } = Strength.Medium;

    /// <summary>A MATCH by the weight needs support at this strength or stronger from one of <see cref="DiscriminatingGroups"/>; HIGH or UNIQUE only (direct evidence first).</summary>
    public Strength MatchSupportStrength { get; init; } = Strength.High;

    /// <summary>
    /// The groups whose support counts for <see cref="MatchSupportStrength"/>; never the name, gender or nationality, which
    /// alone never conclude, nor what news states (STATED_*), which is supplementary.
    /// </summary>
    public IReadOnlyList<EvidenceGroup> DiscriminatingGroups { get; init; } =
        [.. Enum.GetValues<EvidenceGroup>().Except(FellegiSunter.PrerequisiteGroups).Except(FellegiSunter.StatedGroups)];

    /// <summary>
    /// The facts more than one group can state, each in its order of precedence: the first group that gives a level stands
    /// for the fact, every other one restates it (listed at 0). Exactly the families of <see cref="FellegiSunter.RestatementFamilies"/>,
    /// each with its structured group first; only the order of the stated groups may change.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<EvidenceGroup>> Facts { get; init; } = FellegiSunter.RestatementFamilies;

    /// <summary>A DATE_OF_BIRTH level's u is multiplied by the number k of Profile birth dates (k above 1 only); false: the set's u as it stands.</summary>
    public bool SeveralDatesFactor { get; init; } = true;

    /// <summary>The cap on k·u for several Profile birth dates, in (0, 1): a chance agreement with one of several dates stays
    /// below 1. It only caps the product: the u used is never below the set's u.</summary>
    public double SeveralDatesUBound { get; init; } = 1 - 1e-6;

    /// <summary>A PARTIAL name at this lowest edit distance or nearer is NAME:PARTIAL_NEAR, farther NAME:PARTIAL_FAR; 0 to 2.</summary>
    public int NearNameEditDistance { get; init; } = 1;

    /// <summary>
    /// Where the set gives NAME:PARTIAL_FAR no parameters and NAME:PARTIAL_NEAR weighs against, a far name takes the near
    /// name's term (recorded as borrowed): a farther name is never weaker evidence against than a nearer one.
    /// </summary>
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
            if (reader.TokenType == JsonTokenType.String)
                foreach (var v in Enum.GetValues<T>())
                    if (reader.ValueTextEquals(EnumCodes.Code(v))) return v;
            throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(EnumCodes.Code(value));
    }

    /// <summary>The trained set fs-synthetic-2 (tools/Aml.MatchEval/FS-SYNTHETIC-2.md), both thresholds null: the weight is recorded and decides nothing.</summary>
    public static FellegiSunterParameters Default { get; } = FromJson(EmbeddedTables.Text("fs-synthetic-2.json"));

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads and validates a parameter set; anything wrong throws <see cref="InvalidOperationException"/> naming it.</summary>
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

    /// <summary>
    /// This set, after checking it: a version, known levels with m and u in (0, 1), thresholds of the right sign and the
    /// guards' floors. A set without a levels table (a file or code that does not give one) takes the default's whole table,
    /// never a merge; a table given empty stays empty, allowed only with both thresholds null.
    /// </summary>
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
        }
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

/// <summary>
/// The Fellegi-Sunter match weight (identity-adjudication.md#calibration-weight). Each compared evidence group gives one
/// level (GROUP:LEVEL), and each fact one term: a stated gender, age or birth date that restates a fact a structured
/// group already compared is listed at 0. The levels are defined here, every number is in <see cref="FellegiSunterParameters"/>.
/// Agreeing with any one of k Profile DOBs is k times as likely by chance, so a DATE_OF_BIRTH level's u is multiplied by k
/// (k above 1 only, the product bounded by <see cref="FellegiSunterParameters.SeveralDatesUBound"/>). The weight is a sum of
/// log2 ratios, never a probability.
/// </summary>
public static class FellegiSunter
{
    private const double InitialM = 0.9;
    private const double InitialU = 0.1;
    private const double ProbabilityMargin = 1e-6;
    private const double RoundingSlack = 1e-9;

    private static readonly string[] SupportStrengths = ["SUPPORT_LOW", "SUPPORT_MEDIUM", "SUPPORT_HIGH", "SUPPORT_UNIQUE"];

    private static readonly EvidenceGroup[] SupportGroups =
        [EvidenceGroup.OtherIdentifier, EvidenceGroup.Employment, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation, EvidenceGroup.Address, EvidenceGroup.EntityIdentifier];

    /// <summary>Every level a pair can give, as GROUP:LEVEL.</summary>
    public static readonly IReadOnlySet<string> AllLevels = new[]
    {
        "NAME:EXACT", "NAME:PARTIAL_READING", "NAME:PARTIAL_NEAR", "NAME:PARTIAL_FAR", "NAME:NATIVE_CONFLICT",
        "GENDER:EXACT", "GENDER:DIFFERENT", "NATIONALITY:EXACT", "NATIONALITY:DIFFERENT",
        "DATE_OF_BIRTH:DAY", "DATE_OF_BIRTH:MONTH", "DATE_OF_BIRTH:YEAR", "DATE_OF_BIRTH:WITHIN_TOLERANCE",
        "DOCUMENT:AGREES", "DOCUMENT:DIFFERENT",
        "STATED_GENDER:AGREES", "STATED_GENDER:DIFFERENT", "STATED_AGE:AGREES", "STATED_AGE:DIFFERENT",
        "STATED_BIRTH_DATE:AGREES", "STATED_BIRTH_DATE:DIFFERENT", "TEMPORAL_ROLE:AGE_IMPLAUSIBLE",
    }.Concat(SupportGroups.SelectMany(g => SupportStrengths.Select(s => $"{EnumCodes.Code(g)}:{s}"))).ToHashSet(StringComparer.Ordinal);

    /// <summary>The groups that are prerequisites, never support: they alone never conclude (<see cref="FellegiSunterParameters.DiscriminatingGroups"/>).</summary>
    public static readonly IReadOnlySet<EvidenceGroup> PrerequisiteGroups = new HashSet<EvidenceGroup> { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality };

    /// <summary>What attached news states beside the name: supplementary, never a discriminating group for a MATCH.</summary>
    public static readonly IReadOnlySet<EvidenceGroup> StatedGroups = new HashSet<EvidenceGroup> { EvidenceGroup.StatedGender, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate };

    /// <summary>
    /// The groups that restate one fact (structure): gender and birth, the structured group first. A set's
    /// <see cref="FellegiSunterParameters.Facts"/> may only reorder the stated groups after it.
    /// </summary>
    public static readonly IReadOnlyList<IReadOnlyList<EvidenceGroup>> RestatementFamilies =
    [
        [EvidenceGroup.Gender, EvidenceGroup.StatedGender],
        [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedAge],
    ];

    public const string NameNear = "NAME:PARTIAL_NEAR";
    public const string NameFar = "NAME:PARTIAL_FAR";

    /// <summary>The pair's counted levels in evidence-group order under <paramref name="parameters"/> (the default set when null): one per compared fact, a level that restates another left out.</summary>
    public static IReadOnlyList<string> Levels(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, FellegiSunterParameters? parameters = null) =>
        [.. Classified(evidence, s, p, parameters ?? FellegiSunterParameters.Default).Where(x => x.Restates is null).Select(x => x.Level)];

    public const string NameExact = "NAME:EXACT";
    public const string NameStatisticsSource = "NAME_STATISTICS";

    /// <summary>
    /// The pair's weight under <paramref name="parameters"/> (<see cref="FellegiSunterParameters.Default"/> when null), the
    /// name's u read from <paramref name="nameFrequency"/> (<see cref="NameFrequencyPolicy.Default"/> when null) as
    /// <see cref="NameFrequencyU"/> gives it.
    /// </summary>
    public static MatchWeight Weigh(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject s, SourceProfile p, FellegiSunterParameters? parameters = null,
        NameFrequencyPolicy? nameFrequency = null)
    {
        var set = parameters ?? FellegiSunterParameters.Default;
        var profileDobCount = Math.Max(1, EvidenceBuilder.ProfileDatesOfBirth(p).Count);
        var terms = Classified(evidence, s, p, set).Select(x => Term(x.Level, x.Restates, set, profileDobCount,
            () => set.NameFrequencyAsU ? NameFrequencyU(s, p, nameFrequency) : null)).ToList();
        return new MatchWeight(set.Version, terms.Sum(t => t.Weight), terms);
    }

    /// <summary>
    /// The share of the population carrying the agreeing name, from the customer's nationality's name statistics: the
    /// estimated namesakes (at least one) over the population the tables count, for the most common agreeing name, with
    /// its source NAME_STATISTICS:&lt;country&gt;. Null where the direct name and birth match's statistics do not apply (the
    /// customer's one nationality has none or the Profile lacks it, no agreeing name of the counted form, no gender, a name
    /// that cannot be read). The match weight uses it as NAME:EXACT's u.
    /// </summary>
    public static (double U, string Source)? NameFrequencyU(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy? nameFrequency = null) =>
        DirectNameBirthMatch.NameEstimateOf(s, p, nameFrequency ?? NameFrequencyPolicy.Default) is var (estimate, country)
            ? (Math.Max(1, estimate.Namesakes) / country.Profile.Population, $"{NameStatisticsSource}:{country.Profile.Country}")
            : null;

    private static MatchWeightTerm Term(string level, string? restates, FellegiSunterParameters set, int profileDobCount, Func<(double U, string Source)?> nameU)
    {
        if (restates is not null) return new(level, null, null, 0, Restates: restates);
        if (!set.Levels.TryGetValue(level, out var p))
            // A farther name is never weaker evidence against than a nearer one: it borrows the near name's term where that weighs against.
            return level == NameFar && set.FarNameTakesNearWeight && set.Levels.TryGetValue(NameNear, out var near) && near.M < near.U
                ? new(level, near.M, near.U, AgreementWeight(near.M, near.U), ParametersFrom: NameNear)
                : new(level, null, null, 0);
        if (level == NameExact && nameU() is var (share, source)) return new(level, p.M, share, AgreementWeight(p.M, share), source);
        // One comparable date keeps the configured u exactly; only the product for several dates is bounded.
        var u = set.SeveralDatesFactor && level.StartsWith("DATE_OF_BIRTH:", StringComparison.Ordinal) && profileDobCount > 1
            ? Math.Max(p.U, Math.Min(p.U * profileDobCount, set.SeveralDatesUBound)) : p.U;
        return new(level, p.M, u, AgreementWeight(p.M, u));
    }

    /// <summary>
    /// Every compared group's level in evidence-group order, with the group whose level it restates: within one of the
    /// set's facts (<see cref="FellegiSunterParameters.Facts"/>) the first group in its order that gives a level stands for
    /// it, and every other one restates it (no term).
    /// </summary>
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

    /// <param name="nameDistance">The lowest edit distance between the names (<see cref="NameComparison.LowestEditDistance"/>), asked only for a PARTIAL name.</param>
    /// <param name="parameters">Gives the near name's edit distance (<see cref="FellegiSunterParameters.NearNameEditDistance"/>); the default set when null.</param>
    internal static string? LevelOf(Evidence e, Func<int?> nameDistance, FellegiSunterParameters? parameters = null)
    {
        var group = EnumCodes.Code(e.Group);
        var level = e.Group switch
        {
            EvidenceGroup.Name => NameLevel(e, nameDistance, (parameters ?? FellegiSunterParameters.Default).NearNameEditDistance),
            EvidenceGroup.Gender or EvidenceGroup.Nationality => Agrees(e) switch { true => "EXACT", false => "DIFFERENT", _ => null },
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
    private static double AgreementWeight(double m, double u) => Math.Log2(m) - Math.Log2(u);

    private static double DisagreementWeight(double m, double u) => Math.Log2((1 - m) / (1 - u));

    /// <summary>
    /// One pair's binary agreement pattern, for the EM estimate below. Support agrees, conflict disagrees. A hit prerequisite
    /// agrees when EXACT and disagrees when CONFLICT or PARTIAL (a PARTIAL name across scripts was not compared).
    /// Everything else, missing on either side included, is left out.
    /// ponytail: binary agreement; the levels above are what the analysis weighs, estimate them once a tool does.
    /// </summary>
    public static IReadOnlyDictionary<EvidenceGroup, bool> Pattern(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence.Values.Select(e => (e.Group, Agrees: Agrees(e))).Where(x => x.Agrees is not null)
            .ToDictionary(x => x.Group, x => x.Agrees!.Value);

    private static bool? Agrees(Evidence e) => e.Direction switch
    {
        Direction.Support => true,
        Direction.Conflict => false,
        Direction.Prerequisite => e.Status switch
        {
            ComparisonStatus.Exact => true,
            ComparisonStatus.Conflict => false,
            ComparisonStatus.Partial when e.Detail != NameComparison.NotComparableCrossScript => false,
            _ => null,
        },
        _ => null,
    };

    /// <summary>
    /// Expectation-maximization over unlabelled agreement patterns (Fellegi-Sunter with conditional independence; a group
    /// missing from a pattern is left out of that pair's likelihood). Returns m and u per group and the match share.
    /// ponytail: one latent class, no interactions between groups; fit a log-linear model if groups prove dependent.
    /// </summary>
    public static Estimate EstimateParameters(IReadOnlyList<IReadOnlyDictionary<EvidenceGroup, bool>> patterns,
        double matchShare = 0.1, int maxIterations = 200, double tolerance = 1e-9)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(matchShare, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(matchShare, 1);
        if (patterns.Count == 0) return new Estimate([], matchShare, 0);
        var groups = patterns.SelectMany(p => p.Keys).Distinct().Order().ToList();
        var m = groups.ToDictionary(g => g, _ => InitialM);
        var u = groups.ToDictionary(g => g, _ => InitialU);
        var share = matchShare;
        var iterations = 0;
        for (; iterations < maxIterations; iterations++)
        {
            var posteriors = MatchPosteriors(patterns, m, u, share);
            var change = Math.Abs(posteriors.Average() - share);
            share = KeepLogFinite(posteriors.Average());
            foreach (var g in groups)
            {
                var (newM, newU) = Reestimate(g, patterns, posteriors, m[g], u[g]);
                change = Math.Max(change, Math.Max(Math.Abs(newM - m[g]), Math.Abs(newU - u[g])));
                (m[g], u[g]) = (newM, newU);
            }
            if (change < tolerance) { iterations++; break; }
        }
        return new Estimate(groups.Select(g => new GroupParameters(g, m[g], u[g])).ToList(), share, iterations);
    }

    private static List<double> MatchPosteriors(IReadOnlyList<IReadOnlyDictionary<EvidenceGroup, bool>> patterns,
        Dictionary<EvidenceGroup, double> m, Dictionary<EvidenceGroup, double> u, double share) =>
        patterns.Select(x =>
        {
            double logMatch = Math.Log(share), logNonMatch = Math.Log(1 - share);
            foreach (var (g, agrees) in x)
            {
                logMatch += Math.Log(agrees ? m[g] : 1 - m[g]);
                logNonMatch += Math.Log(agrees ? u[g] : 1 - u[g]);
            }
            return 1 / (1 + Math.Exp(logNonMatch - logMatch));
        }).ToList();

    private static (double M, double U) Reestimate(EvidenceGroup g, IReadOnlyList<IReadOnlyDictionary<EvidenceGroup, bool>> patterns,
        List<double> posteriors, double previousM, double previousU)
    {
        double matchAgree = 0, matchSeen = 0, nonMatchAgree = 0, nonMatchSeen = 0;
        for (var i = 0; i < patterns.Count; i++)
            if (patterns[i].TryGetValue(g, out var agrees))
            {
                matchSeen += posteriors[i];
                nonMatchSeen += 1 - posteriors[i];
                if (agrees) { matchAgree += posteriors[i]; nonMatchAgree += 1 - posteriors[i]; }
            }
        return (KeepLogFinite(matchSeen > 0 ? matchAgree / matchSeen : previousM),
            KeepLogFinite(nonMatchSeen > 0 ? nonMatchAgree / nonMatchSeen : previousU));
    }

    private static double KeepLogFinite(double probability) => Math.Clamp(probability, ProbabilityMargin, 1 - ProbabilityMargin);

    /// <summary>Total weight of a pattern under estimated parameters; a group without parameters weighs nothing.</summary>
    public static double Weight(IReadOnlyDictionary<EvidenceGroup, bool> pattern, Estimate estimate) =>
        pattern.Sum(x => estimate.Groups.FirstOrDefault(g => g.Group == x.Key) is { } g
            ? x.Value ? AgreementWeight(g.M, g.U) : DisagreementWeight(g.M, g.U)
            : 0);

    /// <summary>
    /// The highest weight threshold that keeps at least <paramref name="minRecall"/> of the labelled matches at or above it,
    /// with the recall and precision it gives on the labelled pairs. Null without a labelled match.
    /// </summary>
    public static Threshold? Calibrate(IReadOnlyList<(double Weight, bool IsMatch)> labelled, double minRecall = 1.0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(minRecall, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minRecall, 1);
        var matches = labelled.Where(x => x.IsMatch).Select(x => x.Weight).OrderDescending().ToList();
        if (matches.Count == 0) return null;
        var matchesToKeep = (int)Math.Ceiling(minRecall * matches.Count - RoundingSlack);
        var threshold = matches[matchesToKeep - 1];
        var above = labelled.Where(x => x.Weight >= threshold).ToList();
        return new Threshold(threshold, (double)matches.Count(w => w >= threshold) / matches.Count, (double)above.Count(x => x.IsMatch) / above.Count);
    }
}

public sealed record GroupParameters(EvidenceGroup Group, double M, double U);

/// <summary>EM result: m and u per group, the estimated match share and the iterations run.</summary>
public sealed record Estimate(IReadOnlyList<GroupParameters> Groups, double MatchShare, int Iterations);

public sealed record Threshold(double Weight, double Recall, double Precision);
