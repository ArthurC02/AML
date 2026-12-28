using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.MatchEval;

internal sealed class FsFit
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

    // Truth is 0 for a same-person pair, 1 for a different-person pair. A person against a Person
    // record carries a weight even when an earlier product rule decided it.
    internal void Observe(int identityTruth, IdentityResult identity)
    {
        if (identityTruth is not (0 or 1) || identity.MatchWeight is not { } weight) return;
        HashSet<EvidenceGroup> emitted = [];
        foreach (var term in weight.Terms)
        {
            if (term.Restates is not null) continue;
            var group = Groups[term.Level];
            if (!emitted.Add(group)) throw new InvalidDataException("Product emitted two levels for one group.");
            observed[term.Level][identityTruth]++;
            compared[group][identityTruth]++;
        }
        foreach (var e in identity.Evidence.Values)
        {
            // Suppressed or unresolved stated readings supply no independent comparison.
            if (emitted.Contains(e.Group) || e.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedGender)
                continue;
            if (e.Status is ComparisonStatus.ProfileMissing or ComparisonStatus.SubjectMissing ||
                e.Detail is EvidenceBuilder.NotComparable or NameComparison.NotComparableCrossScript or ReasonCodes.AgeNotComparable)
                continue;
            // For example, a structured DOB conflict is a comparison without a product weight term.
            compared[e.Group][identityTruth]++;
        }
    }

    internal Result Finish(int minimum = DefaultMinimum)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimum, 1);
        var parameters = new SortedDictionary<string, FellegiSunterLevel>(StringComparer.Ordinal);
        List<LevelEstimate> estimates = [];
        var outcomes = Groups.Values.CountBy(g => g).ToDictionary(k => k.Key, k => k.Value + 1);
        foreach (var level in Groups.Keys.Order(StringComparer.Ordinal))
        {
            var group = Groups[level];
            var exposure = compared[group];
            var count = observed[level];
            // K emitted levels and the residual outcome (compared, no level) exhaust a group.
            double? Rate(int side) => exposure[side] == 0 ? null :
                (count[side] + Pseudocount) / (exposure[side] + Pseudocount * outcomes[group]);
            double? m = Rate(0), u = Rate(1);
            string reason;
            double weight = 0;
            if (count[0] < minimum || count[1] < minimum) reason = "below minimum";
            else if (m == u) reason = "equal rates";
            else if (IsDifference(level) == (m > u)) reason = "opposite sign";
            else
            {
                parameters.Add(level, new(m!.Value, u!.Value));
                weight = Math.Log2(m.Value) - Math.Log2(u.Value);
                reason = "weighted";
            }
            estimates.Add(new(level, count[0], count[1], exposure[0], exposure[1], m, u, weight, reason));
        }
        return new(new FellegiSunterParameters
        {
            Version = Version,
            Levels = parameters,
            NameFrequencyAsU = true,
            NoMatchAtOrBelow = null,
            MatchAtOrAbove = null
        }.Validated(), estimates);
    }

    // Reapply through Decide. Several dates or a common name can reduce an agreement to zero.
    internal static IReadOnlyDictionary<string, EffectiveRange> EffectiveWeights(IEnumerable<FsCase> cases,
        FellegiSunterParameters set, CancellationToken token)
    {
        SortedDictionary<string, EffectiveRange> ranges = new(StringComparer.Ordinal);
        foreach (var customer in cases)
        {
            token.ThrowIfCancellationRequested();
            foreach (var pair in customer.Pairs)
            {
                if (pair.IdentityTruth is not (0 or 1) || pair.Identity.MatchWeight is null) continue;
                var decision = IdentityDecisionPolicy.Decide(new(customer.Subject, pair.Profile, pair.News, customer.Date), new(matchWeight: set));
                foreach (var term in decision.MatchWeight!.Terms)
                {
                    if (term.M is null) continue;
                    if (!double.IsFinite(term.Weight)) throw new InvalidDataException($"Nonfinite observed weight for {term.Level}.");
                    var previous = ranges.GetValueOrDefault(term.Level);
                    bool opposite = IsDifference(term.Level) ? term.Weight > 0 : term.Weight < 0;
                    ranges[term.Level] = new((previous?.Count ?? 0) + 1,
                        Math.Min(previous?.Minimum ?? term.Weight, term.Weight),
                        Math.Max(previous?.Maximum ?? term.Weight, term.Weight),
                        (previous?.Opposite ?? 0) + (opposite ? 1 : 0));
                }
            }
        }
        return ranges;
    }

    internal static Result FilterWeights(Result fitted, IEnumerable<FsCase> trainingCases, CancellationToken token)
    {
        var ranges = EffectiveWeights(trainingCases, fitted.Parameters, token);
        var parameters = new SortedDictionary<string, FellegiSunterLevel>(StringComparer.Ordinal);
        List<LevelEstimate> levels = [];
        foreach (var estimate in fitted.Levels)
        {
            if (!fitted.Parameters.Levels.TryGetValue(estimate.Level, out var probabilities))
            {
                levels.Add(estimate);
                continue;
            }
            if (!ranges.TryGetValue(estimate.Level, out var range) || range.Count != estimate.Same + estimate.Different)
                throw new InvalidDataException($"Fitting and weight verification used different observations for {estimate.Level}.");
            if (range.Opposite > 0)
                levels.Add(estimate with { Effective = range, Reason = "opposite pair weight", Weight = 0 });
            else
            {
                parameters.Add(estimate.Level, probabilities);
                levels.Add(estimate with { Effective = range });
            }
        }
        return new(fitted.Parameters with { Levels = parameters }, levels);
    }

    private static bool IsDifference(string level) => level[(level.IndexOf(':') + 1)..] switch
    {
        "PARTIAL_READING" or "PARTIAL_NEAR" or "PARTIAL_FAR" or "NATIVE_CONFLICT" or "DIFFERENT" or "AGE_IMPLAUSIBLE" => true,
        "EXACT" or "DAY" or "MONTH" or "YEAR" or "WITHIN_TOLERANCE" or "AGREES"
            or "SUPPORT_LOW" or "SUPPORT_MEDIUM" or "SUPPORT_HIGH" or "SUPPORT_UNIQUE" => false,
        _ => throw new InvalidDataException($"No polarity specified for {level}."),
    };

    internal static void SelfCheck()
    {
        var fit = new FsFit();
        void Pair(int truth, bool different, bool birthConflict)
        {
            var status = different ? ComparisonStatus.Conflict : ComparisonStatus.Exact;
            var gender = new Evidence(EvidenceGroup.Gender, Direction.Prerequisite, status);
            var birth = new Evidence(EvidenceGroup.DateOfBirth, Direction.Conflict, birthConflict ? ComparisonStatus.Conflict : ComparisonStatus.ProfileMissing);
            var stated = new Evidence(EvidenceGroup.StatedGender, Direction.Neutral, ComparisonStatus.Exact);
            var evidence = new[] { gender, birth, stated }.ToDictionary(e => e.Group);
            var term = new MatchWeightTerm(different ? "GENDER:DIFFERENT" : "GENDER:EXACT", null, null, 0);
            fit.Observe(truth, new IdentityResult(evidence, null, null, IdentityDecision.Review, []) { MatchWeight = new("fixture", 0, [term, new("STATED_GENDER:AGREES", null, null, 0, Restates: "GENDER")]) });
        }
        Pair(0, true, true);
        Pair(0, true, false);
        Pair(0, false, false);
        Pair(1, true, false);
        Pair(1, false, false);
        Pair(1, false, false);
        Pair(2, false, true);
        var result = fit.Finish(1);
        var exact = result.Levels.Single(r => r.Level == "GENDER:EXACT");
        var birth = result.Levels.Single(r => r.Level == "DATE_OF_BIRTH:DAY");
        var stated = result.Levels.Single(r => r.Level == "STATED_GENDER:AGREES");
        if (exact.Same != 1 || exact.Different != 2 || exact.SameCompared != 3 || exact.DifferentCompared != 3 ||
            exact.M != 1.5 / 4.5 || exact.U != 2.5 / 4.5 || exact.Reason != "opposite sign" ||
            birth.SameCompared != 1 || birth.DifferentCompared != 0 || stated.SameCompared != 0 ||
            result.Parameters.Levels.Count != 0 || result.Levels.Count != FellegiSunter.AllLevels.Count)
            throw new InvalidDataException("FS supervised counts, denominators or sign exclusion differ.");

        // Flip the fitted signs with additional true agreements and true differences.
        for (var i = 0; i < 3; i++)
        {
            Pair(0, false, false);
            Pair(1, true, false);
        }
        var supported = fit.Finish(2).Parameters;
        if (supported.Levels.Count != 2 || supported.Levels["GENDER:EXACT"] != new FellegiSunterLevel(4.5 / 7.5, 2.5 / 7.5) ||
            supported.Levels["GENDER:DIFFERENT"] != new FellegiSunterLevel(2.5 / 7.5, 4.5 / 7.5) ||
            fit.Finish(3).Parameters.Levels.Count != 0)
            throw new InvalidDataException("FS supervision must require the minimum on both sides and preserve supported ratios.");
        CheckEffectiveDates();
    }

    private static void CheckEffectiveDates()
    {
        const string level = "DATE_OF_BIRTH:DAY";
        var dob = new PartialDate(1980, 5, 20);
        ScreenedSubject customer = new(SubjectRole.Customer, null, ["Fixture"], null, dob, [], null, null, null, null, [], []);
        SourceProfile profile = new(ProfileKey.Of("1"), null, ["Fixture"], [dob, new(1980, 6, 20)], [], [], [], [], [], [], null, [], []);
        var date = new DateOnly(2026, 11, 26);
        var identity = IdentityDecisionPolicy.Decide(new(customer, profile, [], date));
        var pair = new FsPair(profile, [], identity, 0, "PEP", ConditionStatus.Hit, ConditionStatus.Hit, default);
        var probabilities = new FellegiSunterLevel(0.6, 0.4);
        var set = new FellegiSunterParameters
        {
            Version = Version,
            Levels = new Dictionary<string, FellegiSunterLevel> { [level] = probabilities },
            NoMatchAtOrBelow = null,
            MatchAtOrAbove = null
        };
        var estimate = new LevelEstimate(level, 1, 0, 1, 0, 0.6, 0.4, Math.Log2(1.5), "weighted");
        var result = FilterWeights(new(set, [estimate]), [new(customer, date, [pair])], CancellationToken.None);
        var range = result.Levels.Single().Effective;
        // The second date doubles u to 0.8. The agreement contributes zero on this pair and remains usable on others.
        if (result.Parameters.Levels.GetValueOrDefault(level) != probabilities ||
            range is not { Count: 1, Opposite: 0, Minimum: 0, Maximum: 0 })
            throw new InvalidDataException("Two Profile birth dates must floor this agreement at zero and keep the fitted level.");
    }
}
