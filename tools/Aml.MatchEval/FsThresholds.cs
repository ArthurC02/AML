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

internal static class FsThresholds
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
        foreach (var t in trials)
        {
            var joint = t.Pairs.Max(p => Predict(p, guardedLower, guardedUpper));
            if (joint != t.Today && joint != ScreeningAssessment.Review && t.Truth != ScreeningAssessment.Review && joint != t.Truth)
                throw new InvalidDataException("The two selected thresholds together make a wrong calibration Case decision.");
        }
        var exposure = Exposures(trials, p => p.Weight <= guardedLower, p => p.Weight >= guardedUpper);
        if (exposure.NoMatchSanction.Wrong + exposure.NoMatchOther.Wrong + exposure.Match.Wrong != 0)
            throw new InvalidDataException("An enabled threshold makes a wrong calibration identity decision.");
        return new(parameters, exposure.NoMatchSanction, exposure.NoMatchOther, exposure.Match, lower, upper, overlapping);
    }

    // Count risk pairs once across full test seeds before reusing Cases at different hit shares.
    internal static FsExposureReport ValidateExposure(IReadOnlyList<FsCase> test, FellegiSunterParameters selected, CancellationToken token) =>
        Exposures(Trials(test, selected, actual: true, token),
            p => p.FsDecision == IdentityDecision.NoMatch, p => p.FsDecision == IdentityDecision.Match);

    internal static FellegiSunterParameters VetoWrongCases(IReadOnlyList<FsCase> test, FellegiSunterParameters proposed, CancellationToken token)
    {
        if (proposed.NoMatchAtOrBelow == null && proposed.MatchAtOrAbove == null) return proposed;

        bool NewlyWrong(FellegiSunterParameters policy)
        {
            foreach (var c in test)
            {
                token.ThrowIfCancellationRequested();
                var truth = c.Pairs.Max(Truth);
                if (truth == ScreeningAssessment.Review) continue;
                var today = c.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision));
                var after = c.Pairs.Max(p => Answer(p.SourceRead, Decide(c, p, policy).Decision));
                if (after != today && after != ScreeningAssessment.Review && after != truth) return true;
            }
            return false;
        }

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
        // The extreme cuts ask the actual product which pairs could ever reach each guarded conclusion.
        var low = Decide(c, p, fitted with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null });
        var weight = low.MatchWeight;
        var negative = weight != null && weight.Terms.Count(t => t.Weight <= fitted.InformativeNegativeWeight) >= fitted.MinimumNegativeGroups;
        // As the product's MATCH guard reads it: the set's strength and discriminating groups.
        var positive = low.Evidence.Values.Any(e => e.IsSupport && e.Strength >= fitted.MatchSupportStrength &&
            fitted.DiscriminatingGroups.Contains(e.Group));
        var canMatch = Decide(c, p, fitted with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue })
            .ReasonCodes.Contains(ReasonCodes.FsWeightMatch);
        // The released default can itself conclude by weight. Its verdict cannot stand in for a disabled cut.
        var baseline = p.Identity.ReasonCodes.Contains(ReasonCodes.FsWeightMatch) || p.Identity.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch)
            ? Decide(c, p, fitted with { NoMatchAtOrBelow = null, MatchAtOrAbove = null }).Decision
            : p.Identity.Decision;
        return new(p.IdentityTruth, p.List == "Sanction", p.SourceRead, baseline, Truth(p),
            weight?.Total ?? 0, negative, positive, low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch), canMatch);
    }

    private static ScreeningAssessment Predict(Pair p, double? low, double? high) =>
        p.CanMatch && p.Weight >= high ? Answer(p.SourceRead, IdentityDecision.Match) :
        p.CanReject && p.Weight <= low ? Answer(p.SourceRead, IdentityDecision.NoMatch) : Answer(p.SourceRead, p.Baseline);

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
                    var decision = p.CanMatch && p.Weight >= policy.MatchAtOrAbove ? IdentityDecision.Match :
                        p.CanReject && p.Weight <= policy.NoMatchAtOrBelow ? IdentityDecision.NoMatch : p.Baseline;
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
        // The outer integer includes every observed guard-qualified pair. More permissive cuts
        // cannot be distinguished on this calibration sample.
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

    internal static IReadOnlyList<FsCaseComparison> Measure(IReadOnlyList<FsCase> cases, FellegiSunterParameters selected, CancellationToken token)
    {
        var outcomes = new Dictionary<FsCase, Outcome>(ReferenceEqualityComparer.Instance);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            outcomes.Add(c, new(c.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision)),
                c.Pairs.Max(p => Answer(p.SourceRead, Decide(c, p, selected).Decision)), c.Pairs.Max(Truth), c.Pairs.Any(p => p.List == "Sanction")));
        }
        var comparisons = new List<FsCaseComparison>();
        foreach (var percent in new[] { 1, 5, 20 })
        {
            var sample = FsTrainingCases.Mix(cases, percent).Select(c => outcomes[c]).ToList();
            comparisons.Add(new(percent, sample.Count, sample.Count(o => o.Truth == ScreeningAssessment.Hit),
                Count(sample, o => o.Today), Count(sample, o => o.After),
                sample.Count(o => o.Today == ScreeningAssessment.Review && o.After == ScreeningAssessment.NoHit),
                sample.Count(o => o.Today == ScreeningAssessment.Review && o.After == ScreeningAssessment.Hit)));
        }
        return comparisons;
    }

    /// <summary>
    /// Each wrong whole-Case answer at each hit share, with the default set (today) and with <paramref name="selected"/>:
    /// list, answer, what decided the deciding pair (its first identity reason code, or the source reading) and the world kind.
    /// </summary>
    internal static IReadOnlyDictionary<string, SortedDictionary<string, int>> WrongCases(IReadOnlyList<FsCase> cases,
        FellegiSunterParameters selected, CancellationToken token)
    {
        var described = new Dictionary<FsCase, (string? Today, string? Trained)>(ReferenceEqualityComparer.Instance);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            var truth = c.Pairs.Max(Truth);
            string? Describe(Func<FsPair, IdentityResult> identity)
            {
                var answers = c.Pairs.Select(p =>
                {
                    var id = identity(p);
                    return (Pair: p, Identity: id, Answer: Answer(p.SourceRead, id.Decision));
                }).ToArray();
                var answer = answers.Max(a => a.Answer);
                if (answer == truth || answer == ScreeningAssessment.Review || truth == ScreeningAssessment.Review) return null;
                // A wrong NO HIT: the same person whose source holds; a wrong HIT: a pair answered HIT that should not be.
                var cause = answer == ScreeningAssessment.NoHit ? answers.First(a => Truth(a.Pair) == ScreeningAssessment.Hit)
                    : answers.First(a => a.Answer == ScreeningAssessment.Hit && Truth(a.Pair) != ScreeningAssessment.Hit);
                var why = cause.Pair.SourceRead != ConditionStatus.Hit && answer == ScreeningAssessment.NoHit
                    ? "source " + cause.Pair.SourceRead : cause.Identity.ReasonCodes is [var first, ..] ? first : "none";
                return $"{(answer == ScreeningAssessment.NoHit ? "NO HIT" : "HIT")} / {cause.Pair.List} / {why} / {c.Kind}";
            }
            described.Add(c, (Describe(p => p.Identity), Describe(p => Decide(c, p, selected))));
        }
        var result = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        foreach (var percent in new[] { 1, 5, 20 })
            foreach (var c in FsTrainingCases.Mix(cases, percent))
                foreach (var (set, text) in new[] { ("today", described[c].Today), ("trained", described[c].Trained) })
                {
                    if (text is null) continue;
                    var key = $"{percent}% {set}";
                    if (!result.TryGetValue(key, out var counts)) result.Add(key, counts = new(StringComparer.Ordinal));
                    counts[text] = counts.GetValueOrDefault(text) + 1;
                }
        return result;
    }

    private static FsCaseCounts Count(List<Outcome> cases, Func<Outcome, ScreeningAssessment> read) =>
        new(cases.Count(o => read(o) == ScreeningAssessment.Review),
            cases.Count(o => o.Sanction && read(o) == ScreeningAssessment.NoHit && o.Truth == ScreeningAssessment.Hit),
            cases.Count(o => !o.Sanction && read(o) == ScreeningAssessment.NoHit && o.Truth == ScreeningAssessment.Hit),
            cases.Count(o => read(o) == ScreeningAssessment.Hit && o.Truth == ScreeningAssessment.NoHit));

    private static IdentityResult Decide(FsCase c, FsPair p, FellegiSunterParameters set) =>
        IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date), new(matchWeight: set));

    private static ScreeningAssessment Answer(ConditionStatus condition, IdentityDecision identity) =>
        AssessmentPolicy.Combine(condition, identity) switch { ScreeningAssessment.NotApplicable => ScreeningAssessment.NoHit, var answer => answer };

    private static ScreeningAssessment Truth(FsPair p) =>
        Answer(p.SourceTruth, p.IdentityTruth switch { 0 => IdentityDecision.Match, 1 => IdentityDecision.NoMatch, _ => IdentityDecision.Review });

    internal static void SelfCheck()
    {
        CheckWrongCaseVeto();
        if (Metrics.ErrorUpper95(0, 298) <= .01 || Metrics.ErrorUpper95(0, 299) > .01 ||
            Metrics.ErrorUpper95(0, 597) <= .005 || Metrics.ErrorUpper95(0, 598) > .005)
            throw new InvalidDataException("The exact one-sided bound must reject insufficient exposure.");
        var different = new Pair(1, false, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.NoHit, -4, true, false, true, false);
        var same = different with { IdentityTruth = 0, Truth = ScreeningAssessment.Hit, Weight = -2 };
        Trial One(Pair p) => new([p], Answer(p.SourceRead, p.Baseline), p.Truth, p.Sanction);
        if (FindCut([One(different), One(same)], [different, same], true) != -3 ||
            ConcludesCorrectCases([new([different, same], ScreeningAssessment.Review, ScreeningAssessment.Hit, false)], -4, true))
            throw new InvalidDataException("The lower cut must protect exposed same persons and leave a partly open Case in review.");
        var positive = same with { CanMatch = true, CanReject = false, Weight = 4 };
        var stranger = positive with { IdentityTruth = 1, Truth = ScreeningAssessment.NoHit, Weight = 2 };
        if (FindCut([One(positive), One(stranger)], [positive, stranger], false) != 3 ||
            ConcludesCorrectCases([One(positive)], 5, false))
            throw new InvalidDataException("The upper cut must protect exposed strangers and retain support after its margin.");
        var lowCandidates = new[] { different with { Weight = 2 }, same with { Weight = 4 } };
        var highCandidates = new[] { positive with { Weight = -2 }, stranger with { Weight = -4 } };
        if (FindCut(lowCandidates.Select(One).ToList(), lowCandidates, true) != 3 ||
            FindCut(highCandidates.Select(One).ToList(), highCandidates, false) != -3)
            throw new InvalidDataException("Threshold search must cover observed scores on both sides of zero.");
        var clustered = Exposure([new([same, same], Answer(same.SourceRead, same.Baseline), same.Truth, false), One(same with { Weight = -5 })],
            true, false, p => p.Weight == -5);
        if (clustered.GuardExposed != 3 || clustered.GuardExposedCases != 2 || clustered.Wrong != 1 || clustered.WrongCases != 1 ||
            Math.Abs(clustered.CaseUpper95!.Value - Math.Sqrt(.95)) > 1e-10)
            throw new InvalidDataException("The error bound for one adverse Case out of two must use unique Cases.");
        List<Trial> crossed = [One(lowCandidates[0]), One(highCandidates[0])];
        crossed.AddRange(Enumerable.Repeat(One(lowCandidates[1] with { Sanction = true }), 598));
        crossed.AddRange(Enumerable.Repeat(One(lowCandidates[1]), 299));
        crossed.AddRange(Enumerable.Repeat(One(highCandidates[1]), 299));
        var disabled = Select(crossed, FellegiSunterParameters.Default with { NoMatchAtOrBelow = null, MatchAtOrAbove = null });
        if (!disabled.OverlappingThresholds || disabled.Parameters.NoMatchAtOrBelow.HasValue || disabled.Parameters.MatchAtOrAbove.HasValue)
            throw new InvalidDataException("Incompatible margin thresholds must leave both bands disabled.");
    }

    private static void CheckWrongCaseVeto()
    {
        // One true hit has been missed by the source reader. Today's remaining REVIEW belongs to
        // a stranger: correctly rejecting that stranger can still close the entire Case incorrectly.
        var customer = new ScreenedSubject(SubjectRole.Customer, null, ["Chang Wen-hua"], null, new PartialDate(1980, 5, 20),
            ["TW"], null, null, null, null, [], []);
        var date = new DateOnly(2026, 5, 20);
        FsPair Listed(string key, string name, string country, int truth, ConditionStatus sourceRead)
        {
            var profile = new SourceProfile(ProfileKey.Of(key), null, [name], [], [country], [], [], [], [], [], null, [], []);
            return new(profile, [], IdentityDecisionPolicy.Decide(new(customer, profile, [], date)), truth,
                "Sanction", sourceRead, ConditionStatus.Hit, StrictGrade.OneError);
        }
        var missed = Listed("DJ:1", "Chang Wen-hua", "TW", 0, ConditionStatus.NotHit);
        var stranger = Listed("DJ:2", "Chang Wen-ming", "JP", 1, ConditionStatus.Hit);
        var test = new FsCase(customer, date, [missed, stranger]);
        var policy = new FellegiSunterParameters
        {
            Version = "fs-case-veto-check",
            NoMatchAtOrBelow = -3,
            MatchAtOrAbove = 10,
            Levels = new Dictionary<string, FellegiSunterLevel>
            {
                ["NAME:PARTIAL_FAR"] = new(.125, .5),
                ["NATIONALITY:DIFFERENT"] = new(.125, .5)
            }
        }.Validated();
        // Project the same pair with its weight decision enabled and then disabled.
        var concluded = stranger with { Identity = Decide(test, stranger, policy) };
        VerifySample([test with { Pairs = [concluded] }], policy, CancellationToken.None);
        var final = VetoWrongCases([test], policy, CancellationToken.None);
        if (test.Pairs.Max(Truth) != ScreeningAssessment.Hit ||
            test.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision)) != ScreeningAssessment.Review ||
            !Decide(test, stranger, policy).ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch) ||
            final.NoMatchAtOrBelow != null || final.MatchAtOrAbove != 10)
            throw new InvalidDataException("A correct stranger rejection creating a wrong Case NO HIT must veto only the lower threshold.");
    }
}
