using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

public static class FellegiSunter
{
    private static readonly string[] SupportStrengths = ["SUPPORT_LOW", "SUPPORT_MEDIUM", "SUPPORT_HIGH", "SUPPORT_UNIQUE"];

    private static readonly EvidenceGroup[] SupportGroups =
        [EvidenceGroup.OtherIdentifier, EvidenceGroup.Employment, EvidenceGroup.Relationship, EvidenceGroup.CompanyAssociation, EvidenceGroup.Address, EvidenceGroup.EntityIdentifier];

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

    public static readonly IReadOnlyList<IReadOnlyList<EvidenceGroup>> RestatementFamilies =
    [
        [EvidenceGroup.Gender, EvidenceGroup.StatedGender],
        [EvidenceGroup.DateOfBirth, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedAge],
    ];

    internal static EvidenceGroup GroupOf(string level) => EnumCodes.ParseCode<EvidenceGroup>(level[..level.IndexOf(':', StringComparison.Ordinal)]);

    public const string NameNear = "NAME:PARTIAL_NEAR";
    public const string NameFar = "NAME:PARTIAL_FAR";

    public const string NameExact = "NAME:EXACT";
    public const string NameStatisticsSource = "NAME_STATISTICS";

    public static MatchWeight Weigh(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedPair pair, IdentityRules rules)
    {
        var weighing = new Weighing(pair, rules.MatchWeight, rules.NameFrequency);
        var terms = weighing.Classified(evidence).Select(x => weighing.Term(x.Level, x.Restates)).ToList();
        return new MatchWeight(rules.MatchWeight.Version, terms.Sum(t => t.Weight), terms);
    }

    public static (double U, string Source)? NameFrequencyU(ScreenedSubject s, SourceProfile p, NameFrequencyPolicy nameFrequency) =>
        DirectNameBirthMatch.NameEstimateOf(s, p, nameFrequency) is var (estimate, country)
            ? (Math.Max(1, estimate.Namesakes) / country.Profile.Population, $"{NameStatisticsSource}:{country.Profile.Country}")
            : null;

    private sealed class Weighing(ScreenedPair pair, FellegiSunterParameters set, NameFrequencyPolicy names)
    {
        private readonly int profileDobCount = Math.Max(1, EvidenceBuilder.ProfileDatesOfBirth(pair.Profile).Count);

        public MatchWeightTerm Term(string level, string? restates)
        {
            if (restates is not null) return new(level, null, null, 0, Restates: restates);
            if (!set.Levels.TryGetValue(level, out var p))
                return level == NameFar && set.FarNameTakesNearWeight && set.Levels.TryGetValue(NameNear, out var near) && near.M < near.U
                    ? new(level, near.M, near.U, Weight(level, near.M, near.U), ParametersFrom: NameNear)
                    : new(level, null, null, 0);
            if (level == NameExact && set.NameFrequencyAsU && NameFrequencyU(pair.Subject, pair.Profile, names) is var (share, source))
                return new(level, p.M, share, Weight(level, p.M, share), source);
            var u = set.SeveralDatesFactor && level.StartsWith("DATE_OF_BIRTH:", StringComparison.Ordinal) && profileDobCount > 1
                ? Math.Max(p.U, Math.Min(p.U * profileDobCount, set.SeveralDatesUBound)) : p.U;
            return new(level, p.M, u, Weight(level, p.M, u));
        }

        public List<(string Level, string? Restates)> Classified(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
        {
            var levels = evidence.Values.OrderBy(e => e.Group)
                .Select(e => (e.Group, Level: LevelOf(e, () => NameComparison.LowestEditDistance(pair.Subject.Names, pair.Profile.Names), set)))
                .Where(x => x.Level is not null).ToList();
            string? Restates(EvidenceGroup g) => (set.Facts.FirstOrDefault(f => f.Contains(g)) ?? []).TakeWhile(x => x != g)
                .Where(x => levels.Any(l => l.Group == x)).Select(x => EnumCodes.Code(x)).FirstOrDefault();
            return [.. levels.Select(x => (x.Level!, Restates(x.Group)))];
        }
    }

    private static double Weight(string level, double m, double u) =>
        Senses[level] == LevelSense.Agrees ? Math.Max(0, AgreementWeight(m, u)) : AgreementWeight(m, u);

    internal static string? LevelOf(Evidence e, Func<int?> nameDistance, FellegiSunterParameters? parameters = null)
    {
        var group = EnumCodes.Code(e.Group);
        var level = e.Group switch
        {
            EvidenceGroup.Name => NameLevel(e, nameDistance, (parameters ?? FellegiSunterParameters.Default).NearNameEditDistance),
            EvidenceGroup.Gender or EvidenceGroup.Nationality => e.Status switch { ComparisonStatus.Exact => "EXACT", ComparisonStatus.Conflict => "DIFFERENT", _ => null },
            EvidenceGroup.DateOfBirth when e.IsSupport => e.Detail == ReasonCodes.DobAgreesWithinTolerance ? "WITHIN_TOLERANCE"
                : e.Strength switch { Strength.High => "DAY", Strength.Medium => "MONTH", Strength.Low => "YEAR", _ => null },
            EvidenceGroup.Document or EvidenceGroup.StatedBirthDate => e.Direction switch { Direction.Support => "AGREES", Direction.Conflict => "DIFFERENT", _ => null },
            EvidenceGroup.StatedGender or EvidenceGroup.StatedAge => e.Status switch { ComparisonStatus.Exact => "AGREES", ComparisonStatus.Conflict => "DIFFERENT", _ => null },
            EvidenceGroup.TemporalRole => e.Detail == ReasonCodes.AgeImplausibleAtDocument ? "AGE_IMPLAUSIBLE" : null,
            _ when e.IsSupport && e.Strength > Strength.None => SupportStrengths[(int)e.Strength - 1],
            _ => null,
        };
        return level is null ? null : $"{group}:{level}";
    }

    private static string? NameLevel(Evidence e, Func<int?> nameDistance, int near) =>
        NativeNames.In(e) ? "NATIVE_CONFLICT"
        : e.Status == ComparisonStatus.Exact ? "EXACT"
        : e.Status != ComparisonStatus.Partial || e.Detail == NameComparison.NotComparableCrossScript ? null
        : e.Detail == Findings.RomanizationVariant ? "PARTIAL_READING"
        : nameDistance() is not { } distance ? null : distance <= near ? "PARTIAL_NEAR" : "PARTIAL_FAR";

    internal static double AgreementWeight(double m, double u) => Math.Log2(m) - Math.Log2(u);
}
