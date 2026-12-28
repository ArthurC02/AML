using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;

namespace Aml.MatchEval;

internal static partial class FsThresholds
{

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

    internal static IReadOnlyDictionary<string, SortedDictionary<string, int>> WrongCases(IReadOnlyList<FsCase> cases,
        FellegiSunterParameters selected, CancellationToken token)
    {
        var described = new Dictionary<FsCase, (string? Today, string? Trained)>(ReferenceEqualityComparer.Instance);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            described.Add(c, (Describe(c, p => p.Identity), Describe(c, p => Decide(c, p, selected))));
        }
        var result = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        foreach (var percent in new[] { 1, 5, 20 })
            CountReasons(percent, FsTrainingCases.Mix(cases, percent).Select(c => described[c]), result);
        return result;
    }

    private static void CountReasons(int percent, IEnumerable<(string? Today, string? Trained)> cases,
        SortedDictionary<string, SortedDictionary<string, int>> result)
    {
        var reasons = cases.SelectMany(c => new[] { ("today", c.Today), ("trained", c.Trained) });
        foreach (var (set, text) in reasons.Where(item => item.Item2 != null))
        {
            var key = $"{percent}% {set}";
            if (!result.TryGetValue(key, out var counts)) result.Add(key, counts = new(StringComparer.Ordinal));
            counts[text!] = counts.GetValueOrDefault(text!) + 1;
        }
    }

    private static string? Describe(FsCase c, Func<FsPair, IdentityResult> identity)
    {
        var truth = c.Pairs.Max(Truth);
        var answers = c.Pairs.Select(p =>
        {
            var id = identity(p);
            return (Pair: p, Identity: id, Answer: Answer(p.SourceRead, id.Decision));
        }).ToArray();
        var answer = answers.Max(a => a.Answer);
        if (answer == truth || answer == ScreeningAssessment.Review || truth == ScreeningAssessment.Review) return null;
        var cause = answer == ScreeningAssessment.NoHit ? answers.First(a => Truth(a.Pair) == ScreeningAssessment.Hit)
            : answers.First(a => a.Answer == ScreeningAssessment.Hit && Truth(a.Pair) != ScreeningAssessment.Hit);
        var why = cause.Identity.ReasonCodes is [var first, ..] ? first : "none";
        if (cause.Pair.SourceRead != ConditionStatus.Hit && answer == ScreeningAssessment.NoHit)
            why = "source " + cause.Pair.SourceRead;
        return $"{(answer == ScreeningAssessment.NoHit ? "NO HIT" : "HIT")} / {cause.Pair.List} / {why} / {c.Kind}";
    }

    private static FsCaseCounts Count(List<Outcome> cases, Func<Outcome, ScreeningAssessment> read) =>
        new(cases.Count(o => read(o) == ScreeningAssessment.Review),
            cases.Count(o => o.Sanction && read(o) == ScreeningAssessment.NoHit && o.Truth == ScreeningAssessment.Hit),
            cases.Count(o => !o.Sanction && read(o) == ScreeningAssessment.NoHit && o.Truth == ScreeningAssessment.Hit),
            cases.Count(o => read(o) == ScreeningAssessment.Hit && o.Truth == ScreeningAssessment.NoHit));

    internal static IdentityResult Decide(FsCase c, FsPair p, FellegiSunterParameters set) =>
        IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date), IdentityRules.Default with { MatchWeight = set });

    private static ScreeningAssessment Answer(ConditionStatus condition, IdentityDecision identity) =>
        AssessmentPolicy.Combine(condition, identity) switch { ScreeningAssessment.NotApplicable => ScreeningAssessment.NoHit, var answer => answer };

    private static ScreeningAssessment Truth(FsPair p) =>
        Answer(p.SourceTruth, p.IdentityTruth switch { 0 => IdentityDecision.Match, 1 => IdentityDecision.NoMatch, _ => IdentityDecision.Review });
}
