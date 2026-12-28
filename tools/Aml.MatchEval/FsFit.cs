using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.MatchEval;

internal sealed partial class FsFit
{
    internal const string Version = "fs-synthetic-1";
    internal const int DefaultMinimum = 5;
    private const double Pseudocount = 0.5;

    internal sealed record LevelEstimate(string Level, long Same, long Different, long SameCompared,
        long DifferentCompared, double? M, double? U, double Weight, string Reason, EffectiveRange? Effective = null);
    internal sealed record Result(FellegiSunterParameters Parameters, IReadOnlyList<LevelEstimate> Levels);
    internal sealed record EffectiveRange(long Count, double Minimum, double Maximum, long Opposite);

    private static readonly Dictionary<string, EvidenceGroup> Groups = FellegiSunter.AllLevels.ToDictionary(
        level => level, level => EnumCodes.TryParseCode<EvidenceGroup>(level[..level.IndexOf(':')], out var group)
            ? group : throw new InvalidDataException($"Unknown product evidence group for {level}."), StringComparer.Ordinal);
    private readonly Dictionary<EvidenceGroup, long[]> compared = Groups.Values.Distinct().ToDictionary(g => g, _ => new long[2]);
    private readonly Dictionary<string, long[]> observed = Groups.Keys.ToDictionary(k => k, _ => new long[2], StringComparer.Ordinal);

    internal void Observe(int identityTruth, IdentityResult identity)
    {
        if (identityTruth is not (0 or 1) || identity.MatchWeight is not { } weight) return;
        HashSet<EvidenceGroup> emitted = [];
        foreach (var term in weight.Terms.Where(t => t.Restates is null))
            ObserveTerm(term.Level, identityTruth, emitted);
        foreach (var e in identity.Evidence.Values.Where(e => IsIndependentComparison(e, emitted)))
            compared[e.Group][identityTruth]++;
    }

    private void ObserveTerm(string level, int identityTruth, HashSet<EvidenceGroup> emitted)
    {
        var group = Groups[level];
        if (!emitted.Add(group)) throw new InvalidDataException("Product emitted two levels for one group.");
        observed[level][identityTruth]++;
        compared[group][identityTruth]++;
    }

    private static bool IsIndependentComparison(Evidence e, HashSet<EvidenceGroup> emitted)
    {
        if (emitted.Contains(e.Group) || e.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender)
            return false;
        return e.Status is not (ComparisonStatus.ProfileMissing or ComparisonStatus.SubjectMissing) &&
            e.Detail is not (EvidenceBuilder.NotComparable or NameComparison.NotComparableCrossScript or ReasonCodes.AgeNotComparable);
    }

    internal Result Finish(int minimum = DefaultMinimum)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimum, 1);
        var parameters = new SortedDictionary<string, FellegiSunterLevel>(StringComparer.Ordinal);
        var outcomes = Groups.Values.CountBy(g => g).ToDictionary(k => k.Key, k => k.Value + 1);
        var estimates = Groups.Keys.Order(StringComparer.Ordinal)
            .Select(level => EstimateLevel(level, minimum, outcomes, parameters)).ToList();
        return new(new FellegiSunterParameters
        {
            Version = Version,
            Levels = parameters,
            NameFrequencyAsU = true,
            NoMatchAtOrBelow = null,
            MatchAtOrAbove = null
        }.Validated(), estimates);
    }

    private sealed record LevelRates(long[] Count, double? M, double? U);

    private LevelEstimate EstimateLevel(string level, int minimum, Dictionary<EvidenceGroup, int> outcomes,
        SortedDictionary<string, FellegiSunterLevel> parameters)
    {
        var group = Groups[level];
        var exposure = compared[group];
        var count = observed[level];
        double? Rate(int side) => exposure[side] == 0 ? null :
            (count[side] + Pseudocount) / (exposure[side] + Pseudocount * outcomes[group]);
        double? m = Rate(0), u = Rate(1);
        var (reason, weight) = ClassifyLevel(level, new(count, m, u), minimum, parameters);
        return new(level, count[0], count[1], exposure[0], exposure[1], m, u, weight, reason);
    }

    private static (string Reason, double Weight) ClassifyLevel(string level, LevelRates rates,
        int minimum, SortedDictionary<string, FellegiSunterLevel> parameters)
    {
        if (rates.Count[0] < minimum || rates.Count[1] < minimum) return ("below minimum", 0);
        if (rates.M == rates.U) return ("equal rates", 0);
        if (IsDifference(level) == (rates.M > rates.U)) return ("opposite sign", 0);
        parameters.Add(level, new(rates.M!.Value, rates.U!.Value));
        return ("weighted", Math.Log2(rates.M.Value) - Math.Log2(rates.U.Value));
    }

    internal static IReadOnlyDictionary<string, EffectiveRange> EffectiveWeights(IEnumerable<FsCase> cases,
        FellegiSunterParameters set, CancellationToken token)
    {
        SortedDictionary<string, EffectiveRange> ranges = new(StringComparer.Ordinal);
        foreach (var customer in cases)
        {
            token.ThrowIfCancellationRequested();
            foreach (var pair in customer.Pairs.Where(p => p.IdentityTruth is 0 or 1 && p.Identity.MatchWeight is not null))
                RecordEffectivePair(customer, pair, set, ranges);
        }
        return ranges;
    }

    private static void RecordEffectivePair(FsCase customer, FsPair pair, FellegiSunterParameters set,
        SortedDictionary<string, EffectiveRange> ranges)
    {
        var decision = IdentityDecisionPolicy.Decide(new(customer.Subject, pair.Profile, pair.News, customer.Date), new(matchWeight: set));
        foreach (var term in decision.MatchWeight!.Terms.Where(t => t.M is not null))
        {
            if (!double.IsFinite(term.Weight)) throw new InvalidDataException($"Nonfinite observed weight for {term.Level}.");
            var previous = ranges.GetValueOrDefault(term.Level);
            bool opposite = IsDifference(term.Level) ? term.Weight > 0 : term.Weight < 0;
            ranges[term.Level] = new((previous?.Count ?? 0) + 1,
                Math.Min(previous?.Minimum ?? term.Weight, term.Weight),
                Math.Max(previous?.Maximum ?? term.Weight, term.Weight),
                (previous?.Opposite ?? 0) + (opposite ? 1 : 0));
        }
    }

    internal static Result FilterWeights(Result fitted, IEnumerable<FsCase> trainingCases, CancellationToken token)
    {
        var ranges = EffectiveWeights(trainingCases, fitted.Parameters, token);
        var parameters = new SortedDictionary<string, FellegiSunterLevel>(StringComparer.Ordinal);
        List<LevelEstimate> levels = [];
        foreach (var estimate in fitted.Levels)
            levels.Add(FilterEstimate(estimate, fitted.Parameters.Levels, ranges, parameters));
        return new(fitted.Parameters with { Levels = parameters }, levels);
    }

    private static LevelEstimate FilterEstimate(LevelEstimate estimate, IReadOnlyDictionary<string, FellegiSunterLevel> fittedLevels,
        IReadOnlyDictionary<string, EffectiveRange> ranges, SortedDictionary<string, FellegiSunterLevel> parameters)
    {
        if (!fittedLevels.TryGetValue(estimate.Level, out var probabilities)) return estimate;
        if (!ranges.TryGetValue(estimate.Level, out var range) || range.Count != estimate.Same + estimate.Different)
            throw new InvalidDataException($"Fitting and weight verification used different observations for {estimate.Level}.");
        if (range.Opposite > 0)
            return estimate with { Effective = range, Reason = "opposite pair weight", Weight = 0 };
        parameters.Add(estimate.Level, probabilities);
        return estimate with { Effective = range };
    }

    private static bool IsDifference(string level) => level[(level.IndexOf(':') + 1)..] switch
    {
        "PARTIAL_READING" or "PARTIAL_NEAR" or "PARTIAL_FAR" or "NATIVE_CONFLICT" or "DIFFERENT" or "AGE_IMPLAUSIBLE" => true,
        "EXACT" or "DAY" or "MONTH" or "YEAR" or "WITHIN_TOLERANCE" or "AGREES"
            or "SUPPORT_LOW" or "SUPPORT_MEDIUM" or "SUPPORT_HIGH" or "SUPPORT_UNIQUE" => false,
        _ => throw new InvalidDataException($"No polarity specified for {level}."),
    };
}
