using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal sealed record FsExposure(int FeatureExposed, int GuardExposed, int Wrong, double? Upper95,
    int GuardExposedCases, int WrongCases, double? CaseUpper95);
internal sealed record FsExposureReport(FsExposure NoMatchSanction, FsExposure NoMatchOther, FsExposure Match);
internal sealed record FsCalibration(FellegiSunterParameters Parameters, FsExposure NoMatchSanction,
    FsExposure NoMatchOther, FsExposure Match, double? ProposedLower, double? ProposedUpper, bool OverlappingThresholds);
internal sealed record FsCaseCounts(int Review, int WrongNoHitSanction, int WrongNoHitOther, int WrongHit);
internal sealed record FsCaseComparison(int HitPercent, int Cases, int TruthHits,
    FsCaseCounts Today, FsCaseCounts Trained, int NewNoHit, int NewHit);

internal static partial class FsThresholds
{
    private sealed record Pair(int IdentityTruth, bool Sanction, ConditionStatus SourceRead,
        IdentityDecision Baseline, ScreeningAssessment Truth, double Weight,
        bool NegativeFeatures, bool PositiveFeature, bool CanReject, bool CanMatch, IdentityDecision? FsDecision = null);
    private sealed record Trial(Pair[] Pairs, ScreeningAssessment Today, ScreeningAssessment Truth, bool Sanction);
    private sealed record Outcome(ScreeningAssessment Today, ScreeningAssessment After, ScreeningAssessment Truth, bool Sanction);

    internal static FsCalibration Select(IReadOnlyList<FsCase> cases, FellegiSunterParameters fitted, CancellationToken token)
    {
        var trials = Trials(cases, fitted, actual: false, token);
        return Select(trials, fitted);
    }

    private static FsCalibration Select(List<Trial> trials, FellegiSunterParameters fitted)
    {
        var allPairs = trials.SelectMany(t => t.Pairs).ToArray();
        var attainable = Exposures(trials, _ => false, _ => false);
        double? lower = null, upper = null;
        if (Pass(attainable.NoMatchSanction, .005) && Pass(attainable.NoMatchOther, .01))
            lower = FindCut(trials, allPairs, lowerSide: true);
        if (Pass(attainable.Match, .01))
            upper = FindCut(trials, allPairs, lowerSide: false);
        double? guardedLower = lower - 1, guardedUpper = upper + 1;
        if (guardedLower.HasValue && !ConcludesCorrectCases(trials, guardedLower.Value, true)) guardedLower = null;
        if (guardedUpper.HasValue && !ConcludesCorrectCases(trials, guardedUpper.Value, false)) guardedUpper = null;
        bool overlapping = guardedLower >= guardedUpper;
        if (overlapping) (guardedLower, guardedUpper) = (null, null);
        var parameters = (fitted with { NoMatchAtOrBelow = guardedLower, MatchAtOrAbove = guardedUpper }).Validated();
        VerifyJoint(trials, guardedLower, guardedUpper);
        var exposure = Exposures(trials, p => p.Weight <= guardedLower, p => p.Weight >= guardedUpper);
        if (exposure.NoMatchSanction.Wrong + exposure.NoMatchOther.Wrong + exposure.Match.Wrong != 0)
            throw new InvalidDataException("An enabled threshold makes a wrong calibration identity decision.");
        return new(parameters, exposure.NoMatchSanction, exposure.NoMatchOther, exposure.Match, lower, upper, overlapping);
    }

    private static void VerifyJoint(List<Trial> trials, double? guardedLower, double? guardedUpper)
    {
        foreach (var t in trials)
        {
            var joint = t.Pairs.Max(p => Predict(p, guardedLower, guardedUpper));
            if (joint != t.Today && joint != ScreeningAssessment.Review && t.Truth != ScreeningAssessment.Review && joint != t.Truth)
                throw new InvalidDataException("The two selected thresholds together make a wrong calibration Case decision.");
        }
    }

    internal static FsExposureReport ValidateExposure(IReadOnlyList<FsCase> test, FellegiSunterParameters selected, CancellationToken token) =>
        Exposures(Trials(test, selected, actual: true, token),
            p => p.FsDecision == IdentityDecision.NoMatch, p => p.FsDecision == IdentityDecision.Match);

    internal static FellegiSunterParameters VetoWrongCases(IReadOnlyList<FsCase> test, FellegiSunterParameters proposed, CancellationToken token)
    {
        if (proposed.NoMatchAtOrBelow == null && proposed.MatchAtOrAbove == null) return proposed;

        bool NewlyWrong(FellegiSunterParameters policy) => test.Any(c => NewlyWrongCase(c, policy, token));

        var verified = proposed;
        if (proposed.NoMatchAtOrBelow.HasValue && NewlyWrong(proposed with { MatchAtOrAbove = null }))
            verified = verified with { NoMatchAtOrBelow = null };
        if (proposed.MatchAtOrAbove.HasValue && NewlyWrong(proposed with { NoMatchAtOrBelow = null }))
            verified = verified with { MatchAtOrAbove = null };
        if (verified.NoMatchAtOrBelow.HasValue && verified.MatchAtOrAbove.HasValue && NewlyWrong(verified))
            verified = verified with { NoMatchAtOrBelow = null, MatchAtOrAbove = null };
        return verified;
    }

    private static List<Trial> Trials(IReadOnlyList<FsCase> cases, FellegiSunterParameters set, bool actual, CancellationToken token)
    {
        var trials = new List<Trial>(cases.Count);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            var pairs = c.Pairs.Select(p =>
            {
                var probe = Probe(c, p, set);
                if (!actual) return probe;
                var result = Decide(c, p, set);
                if (result.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch) || result.ReasonCodes.Contains(ReasonCodes.FsWeightMatch))
                    return probe with { FsDecision = result.Decision };
                return probe;
            }).ToArray();
            trials.Add(new(pairs, c.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision)), pairs.Max(p => p.Truth), pairs.Any(p => p.Sanction)));
        }
        return trials;
    }

    private static Pair Probe(FsCase c, FsPair p, FellegiSunterParameters fitted)
    {
        var low = Decide(c, p, fitted with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null });
        var weight = low.MatchWeight;
        var negative = weight != null && weight.Terms.Count(t => t.Weight <= fitted.InformativeNegativeWeight) >= fitted.MinimumNegativeGroups;
        var positive = low.Evidence.Values.Any(e => e.IsSupport && e.Strength >= fitted.MatchSupportStrength &&
            fitted.DiscriminatingGroups.Contains(e.Group));
        var canMatch = Decide(c, p, fitted with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue })
            .ReasonCodes.Contains(ReasonCodes.FsWeightMatch);
        var baseline = p.Identity.ReasonCodes.Contains(ReasonCodes.FsWeightMatch) || p.Identity.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch)
            ? Decide(c, p, fitted with { NoMatchAtOrBelow = null, MatchAtOrAbove = null }).Decision
            : p.Identity.Decision;
        return new(p.IdentityTruth, p.List == "Sanction", p.SourceRead, baseline, Truth(p),
            weight?.Total ?? 0, negative, positive, low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch), canMatch);
    }

    private static bool NewlyWrongCase(FsCase c, FellegiSunterParameters policy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var truth = c.Pairs.Max(Truth);
        if (truth == ScreeningAssessment.Review) return false;
        var today = c.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision));
        var after = c.Pairs.Max(p => Answer(p.SourceRead, Decide(c, p, policy).Decision));
        return after != today && after != ScreeningAssessment.Review && after != truth;
    }

    private static IdentityDecision Project(Pair p, double? low, double? high)
    {
        if (p.CanMatch && p.Weight >= high) return IdentityDecision.Match;
        return p.CanReject && p.Weight <= low ? IdentityDecision.NoMatch : p.Baseline;
    }

    private static ScreeningAssessment Predict(Pair p, double? low, double? high) =>
        Answer(p.SourceRead, Project(p, low, high));

    internal static void VerifySample(IReadOnlyList<FsCase> sample, FellegiSunterParameters selected, CancellationToken token)
    {
        foreach (var c in sample)
        {
            token.ThrowIfCancellationRequested();
            var pairs = c.Pairs.Select(p => Probe(c, p, selected)).ToArray();
            foreach (var policy in new[] { selected, selected with { NoMatchAtOrBelow = null, MatchAtOrAbove = null },
                selected with { NoMatchAtOrBelow = -1, MatchAtOrAbove = 1 } })
            {
                for (int i = 0; i < pairs.Length; i++)
                {
                    var p = pairs[i];
                    var actual = Decide(c, c.Pairs[i], policy);
                    var decision = Project(p, policy.NoMatchAtOrBelow, policy.MatchAtOrAbove);
                    if (actual.Decision != decision || Answer(p.SourceRead, actual.Decision) != Predict(p, policy.NoMatchAtOrBelow, policy.MatchAtOrAbove))
                        throw new InvalidDataException("The calibration projection differs from the product decision.");
                }
            }
        }
    }

    private static FsExposureReport Exposures(List<Trial> trials, Func<Pair, bool> reject, Func<Pair, bool> match) =>
        new(Exposure(trials, lower: true, sanction: true, reject), Exposure(trials, lower: true, sanction: false, reject),
            Exposure(trials, lower: false, sanction: null, match));

    private static FsExposure Exposure(List<Trial> trials, bool lower, bool? sanction, Func<Pair, bool> crosses)
    {
        int features = 0, guarded = 0, wrong = 0, exposedCases = 0, wrongCases = 0;
        foreach (var t in trials)
        {
            int previousGuarded = guarded, previousWrong = wrong;
            foreach (var p in t.Pairs)
            {
                if (p.IdentityTruth != (lower ? 0 : 1) || (sanction.HasValue && p.Sanction != sanction)) continue;
                if (lower ? p.NegativeFeatures : p.PositiveFeature) features++;
                if (!(lower ? p.CanReject : p.CanMatch)) continue;
                guarded++;
                if (crosses(p)) wrong++;
            }
            if (guarded > previousGuarded) exposedCases++;
            if (wrong > previousWrong) wrongCases++;
        }
        return new(features, guarded, wrong, Metrics.ErrorUpper95(wrong, guarded), exposedCases, wrongCases, Metrics.ErrorUpper95(wrongCases, exposedCases));
    }

    private static bool Pass(FsExposure exposure, double limit) => exposure.Upper95 <= limit && exposure.CaseUpper95 <= limit;

    private static double? FindCut(List<Trial> trials, Pair[] pairs, bool lowerSide)
    {
        var eligible = pairs.Where(p => lowerSide ? p.CanReject : p.CanMatch).ToArray();
        if (eligible.Length == 0) return null;
        var first = lowerSide ? Math.Ceiling(eligible.Max(p => p.Weight)) : Math.Floor(eligible.Min(p => p.Weight));
        var last = lowerSide ? Math.Ceiling(eligible.Min(p => p.Weight)) : Math.Floor(eligible.Max(p => p.Weight));
        for (var cut = first; lowerSide ? cut >= last : cut <= last; cut += lowerSide ? -1 : 1)
        {
            if (eligible.Any(p => lowerSide ? p.IdentityTruth == 0 && p.Weight <= cut : p.IdentityTruth == 1 && p.Weight >= cut))
                continue;
            if (ConcludesCorrectCases(trials, cut, lowerSide)) return cut;
        }
        return null;
    }

    private static bool ConcludesCorrectCases(List<Trial> trials, double cut, bool lowerSide)
    {
        bool concluded = false;
        foreach (var t in trials)
        {
            var predicted = t.Pairs.Max(p => Predict(p, lowerSide ? cut : null, lowerSide ? null : cut));
            if (predicted == t.Today || predicted == ScreeningAssessment.Review || t.Truth == ScreeningAssessment.Review) continue;
            if (predicted != t.Truth) return false;
            concluded = true;
        }
        return concluded;
    }
}
