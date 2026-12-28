using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;

namespace Aml.MatchEval;

internal static class Sweep
{
    private sealed record Pair(int Truth, IdentityDecision Decision, IdentityDecision DefaultDecision, string? FirstReason, bool CanMatch, bool CanReject, bool OneDocument, double? Weight);
    private static readonly string[] DirectReasons = ["DIRECT_DOCUMENT_MATCH", "DIRECT_NAME_BIRTH_MATCH", "DIRECT_DOCUMENT_BIRTH_MATCH", ReasonCodes.DirectEntityIdentifierMatch];
    private static readonly FellegiSunterParameters Default = FellegiSunterParameters.Default;
    private static readonly FellegiSunterParameters BeforeWeight = Default with { MatchAtOrAbove = null, NoMatchAtOrBelow = null };
    private static readonly FellegiSunterParameters OpenMatch = Default with { MatchAtOrAbove = double.MinValue, NoMatchAtOrBelow = null };
    private static readonly FellegiSunterParameters OpenReject = Default with { MatchAtOrAbove = null, NoMatchAtOrBelow = double.MaxValue };

    internal static async Task<object> Run(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        int[] Seeds(string key, string fallback) => options.GetValueOrDefault(key, fallback).Split(',')
            .Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        int cases = int.Parse(options.GetValueOrDefault("cases", "5000"), CultureInfo.InvariantCulture);
        int profiles = int.Parse(options.GetValueOrDefault("profiles", "12000"), CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cases);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(profiles);
        double Cut(string key, string fallback)
        {
            var value = double.Parse(options.GetValueOrDefault(key, fallback), CultureInfo.InvariantCulture);
            if (!double.IsFinite(value)) throw new ArgumentException($"Sweep {key} must be finite.");
            return value;
        }
        var matchCut = Cut("match", "23.61");
        var noMatchCut = Cut("noMatch", "-7.07");
        var training = Seeds("trainingSeeds", "101,102,103");
        var calibration = Seeds("calibrationSeeds", "201,202,203");
        var test = Seeds("testSeeds", "301,302,303");
        var fresh = Seeds("freshSeeds", "501,502,503");
        int[] seeds = [.. training, .. calibration, .. test, .. fresh];
        if (seeds.Distinct().Count() != seeds.Length) throw new ArgumentException("Sweep cohorts need distinct seeds.");

        var sets = new Dictionary<string, List<Pair>>();
        foreach (var set in new[] { "synthetic", "adversarial", "realshape" })
        {
            List<Pair> pairs = [];
            foreach (var fixture in Decide.Cases(set, SyntheticAssumptions.Default.Seed))
            {
                token.ThrowIfCancellationRequested();
                var input = TxtCaseReader.ReadFiles(fixture.Files);
                Dictionary<string, IdentityResult> Decisions(FellegiSunterParameters policy) =>
                    CaseAnalyzer.Analyze(input, SyntheticAssumptions.Default.AsOf, CaseLoad.Stages(input), new(matchWeight: policy)).Hits
                        .ToDictionary(h => h.Profile.ProfileKey.ToString(), h => h.Identity);
                var baseline = Decisions(BeforeWeight);
                var current = Decisions(Default);
                var match = Decisions(OpenMatch);
                var reject = Decisions(OpenReject);
                foreach (var truth in fixture.Candidates)
                    pairs.Add(Observe(truth.SamePerson ? 0 : 1, baseline[truth.ProfileKey], current[truth.ProfileKey].Decision, match[truth.ProfileKey], reject[truth.ProfileKey]));
            }
            sets.Add("decide-" + set, pairs);
        }

        var text = FsTextSettings.Load(FsTextSettings.DefaultPath);
        foreach (var (set, cohort, withText) in new[] { ("text-train", training, true), ("text-calib", calibration, true),
                     ("text-test", test, true), ("text-fresh", fresh, true), ("plain-fresh", fresh, false) })
        {
            List<Pair> pairs = [];
            foreach (int seed in cohort)
            {
                var world = withText ? FsTextWorld.For(seed, text, text.Errors.Settings[text.Errors.Deliver], new()) : null;
                var attached = await FsTrainingCases.Generate(seed, cases, profiles, token, world);
                foreach (var c in attached)
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var p in c.Pairs)
                    {
                        IdentityResult DecideWith(FellegiSunterParameters policy) =>
                            IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date), new(matchWeight: policy));
                        pairs.Add(Observe(p.IdentityTruth, DecideWith(BeforeWeight), p.Identity.Decision, DecideWith(OpenMatch), DecideWith(OpenReject)));
                    }
                }
            }
            sets.Add(set, pairs);
        }
        var reports = sets.ToDictionary(s => s.Key, s => Report(s.Value, matchCut, noMatchCut));
        reports.Add("pooled-all", Report(sets.Values.SelectMany(pairs => pairs).ToList(), matchCut, noMatchCut));
        reports.Add("pooled-nontraining", Report(sets.Where(s => s.Key != "text-train").SelectMany(s => s.Value).ToList(), matchCut, noMatchCut));
        return reports;
    }

    private static Pair Observe(int truth, IdentityResult baseline, IdentityDecision current, IdentityResult match, IdentityResult reject) =>
        new(truth, baseline.Decision, current, baseline.ReasonCodes.Count > 0 ? baseline.ReasonCodes[0] : null, match.ReasonCodes.Contains(ReasonCodes.FsWeightMatch),
            reject.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch), reject.ReasonCodes.Contains(ReasonCodes.FsWeightNegativesOneDocument),
            (baseline.MatchWeight ?? match.MatchWeight ?? reject.MatchWeight)?.Total);

    private static object Report(List<Pair> pairs, double matchCut, double noMatchCut)
    {
        var labelled = pairs.Where(p => p.Truth is 0 or 1).ToArray();
        object[] Grid(bool match)
        {
            var eligible = labelled.Where(p => p.Weight.HasValue && (match ? p.CanMatch : p.CanReject)).ToArray();
            double[] thresholds = match ? [16, 18, 20, 22, 22.67, matchCut, 24, 26, 28]
                : [-12, -10, -8, -7.93, -7.07, noMatchCut, -6, -4, -2, 0];
            return thresholds.Distinct().Order().Select(threshold =>
            {
                var concluded = eligible.Where(p => match ? p.Weight >= threshold : p.Weight <= threshold).ToArray();
                var wrong = concluded.Count(p => p.Truth == (match ? 1 : 0));
                if (match) return (object)new { threshold, concluded = concluded.Length, wrong };
                return new { threshold, concluded = concluded.Length, wrong, closedByOneDocument = labelled.Count(p => p.OneDocument && p.Weight <= threshold) };
            }).ToArray();
        }
        return new
        {
            labelled = labelled.Length,
            unknownExcluded = pairs.Count - labelled.Length,
            directMatches = DirectReasons
                .ToDictionary(reason => reason, reason => new
                {
                    concluded = labelled.Count(p => p.FirstReason == reason),
                    wrong = labelled.Count(p => p.FirstReason == reason && p.Truth == 1)
                }),
            defaultMatch = labelled.Count(p => p.DefaultDecision == IdentityDecision.Match),
            defaultNoMatch = labelled.Count(p => p.DefaultDecision == IdentityDecision.NoMatch),
            defaultProbableMatch = labelled.Count(p => p.DefaultDecision == IdentityDecision.ProbableMatch),
            defaultReview = labelled.Count(p => p.DefaultDecision == IdentityDecision.Review),
            baselineMatch = labelled.Count(p => p.Decision == IdentityDecision.Match),
            baselineNoMatch = labelled.Count(p => p.Decision == IdentityDecision.NoMatch),
            baselineProbableMatch = labelled.Count(p => p.Decision == IdentityDecision.ProbableMatch),
            baselineReview = labelled.Count(p => p.Decision == IdentityDecision.Review),
            match = Grid(true),
            noMatch = Grid(false)
        };
    }
}
