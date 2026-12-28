using Aml.Core.Cases.Scoring;

namespace Aml.MatchEval;

internal sealed record Observation(bool? Same, string Decision, decimal? Score, string Reason, bool Against);

internal static class Metrics
{
    private static decimal? Rate(long numerator, long denominator) =>
        denominator == 0 ? null : Math.Round((decimal)numerator / denominator, 4);

    internal static object Summarize(IEnumerable<Observation> observations)
    {
        var all = observations.ToArray();
        var known = all.Where(x => x.Same.HasValue).ToArray();
        var decisions = all.GroupBy(x => x.Decision).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count());
        var decided = all.Count(x => x.Decision is "MATCH" or "NO_MATCH");
        return new
        {
            pairs = all.Length,
            decided,
            decidedRate = Rate(decided, all.Length),
            reviewWithEvidenceAgainst = all.Count(x => x.Against),
            decisions,
            byConcludingRule = all.Where(x => x.Decision is "MATCH" or "NO_MATCH")
                .GroupBy(x => (x.Decision, x.Reason)).OrderBy(g => g.Key.Decision, StringComparer.Ordinal)
                .ThenBy(g => g.Key.Reason, StringComparer.Ordinal).Select(g => new { g.Key.Decision, g.Key.Reason, count = g.Count() }).ToArray(),
            scorePolicy = ScoringPolicy.Proposed.Version,
            truth = known.Length == 0 ? null : SummarizeTruth(known)
        };
    }

    private static object SummarizeTruth(Observation[] known)
    {
        int Cell(bool same, string level) => known.Count(x => x.Same == same && x.Decision == level);
        int tp = Cell(true, "MATCH"), fp = Cell(false, "MATCH"), tn = Cell(false, "NO_MATCH"), fn = Cell(true, "NO_MATCH");
        return new
        {
            pairs = known.Length,
            same = new { match = tp, review = Cell(true, "REVIEW"), noMatch = fn },
            different = new { match = fp, review = Cell(false, "REVIEW"), noMatch = tn },
            wrongMatch = fp,
            wrongNoMatch = fn,
            matchPrecision = Rate(tp, tp + fp),
            matchRecallAmongDecided = Rate(tp, tp + fn),
            noMatchPrecision = Rate(tn, tn + fn),
            noMatchRecallAmongDecided = Rate(tn, tn + fp),
            reviewWithEvidenceAgainst = ReviewAgainst(known),
            sameInReviewByFirstReason = ReviewReasons(known, true),
            differentInReviewByFirstReason = ReviewReasons(known, false),
            proposedScore = Curve(known.Where(x => x.Score.HasValue).Select(x => (x.Score!.Value, x.Same!.Value))),
            decisionLevel = Curve(known.Select(x => (DecisionLevel(x.Decision), x.Same!.Value)))
        };
    }

    private static object ReviewAgainst(Observation[] known) => new
    {
        same = known.Count(x => x.Same == true && x.Against),
        different = known.Count(x => x.Same == false && x.Against),
        differentShare = Rate(known.Count(x => x.Same == false && x.Against), known.Count(x => x.Against))
    };

    private static Dictionary<string, int> ReviewReasons(Observation[] known, bool same) =>
        known.Where(x => x.Same == same && x.Decision == "REVIEW")
            .GroupBy(x => x.Reason).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());

    private static decimal DecisionLevel(string decision) => decision switch
    {
        "NO_MATCH" => 0m,
        "REVIEW" => 1m,
        "MATCH" => 2m,
        _ => throw new InvalidDataException()
    };

    internal sealed record Point(decimal? Threshold, decimal TruePositiveRate, decimal FalsePositiveRate);
    internal sealed record Roc(int Same, int Different, decimal? Auc, List<Point> Points);

    private static Roc Curve(IEnumerable<(decimal Score, bool Same)> rows)
    {
        var groups = rows.GroupBy(x => x.Score).OrderByDescending(g => g.Key)
            .Select(g => (score: g.Key, positive: g.Count(x => x.Same), negative: g.Count(x => !x.Same))).ToArray();
        int positives = groups.Sum(x => x.positive), negatives = groups.Sum(x => x.negative);
        if (positives == 0 || negatives == 0) return new(positives, negatives, null, []);
        var points = new List<Point> { new(null, 0, 0) };
        int seenPos = 0, seenNeg = 0;
        decimal wins = 0;
        foreach (var (score, positive, negative) in groups)
        {
            wins += negative * ((decimal)seenPos + positive / 2m);
            seenPos += positive;
            seenNeg += negative;
            points.Add(new(score, (decimal)seenPos / positives, (decimal)seenNeg / negatives));
        }
        return new(positives, negatives, Math.Round(wins / positives / negatives, 4), points);
    }

    internal static double? ErrorUpper95(long errors, long n)
    {
        if (n == 0) return null;
        if (errors == n) return 1;
        if (errors == 0) return -double.ExpM1(Math.Log(.05) / n);
        double logChoose = LogFactorial(n) - LogFactorial(errors) - LogFactorial(n - errors);
        double low = (double)errors / n, high = 1;
        for (int i = 0; i < 48; ++i)
        {
            double p = (low + high) / 2;
            if (LogBinomialCdf(errors, n, logChoose, p) > Math.Log(.05)) low = p;
            else high = p;
        }
        return high;
    }

    private static double LogBinomialCdf(long errors, long n, double logChoose, double p)
    {
        double odds = (1 - p) / p, sum = 1, term = 1;
        for (long k = errors; k > 0; --k)
        {
            term *= k * odds / (n - k + 1);
            sum += term;
            if (term <= 1e-15 * sum) break;
        }
        return logChoose + errors * Math.Log(p) + (n - errors) * double.LogP1(-p) + Math.Log(sum);
    }

    private static double LogFactorial(long n)
    {
        if (n < 32)
        {
            double sum = 0;
            for (int i = 2; i <= n; ++i) sum += Math.Log(i);
            return sum;
        }
        double x = n, inv = 1 / x;
        return (x + .5) * Math.Log(x) - x + .5 * Math.Log(2 * Math.PI)
            + inv * (1.0 / 12 - inv * inv * (1.0 / 360 - inv * inv / 1260));
    }

    internal static void SelfCheck()
    {
        if (Curve([(1, true), (1, false)]).Auc != 0.5m || Curve([(2, true), (1, false)]).Auc != 1m
            || Curve([(1, true), (2, false)]).Auc != 0m || Curve([(1, true)]).Auc.HasValue)
            throw new InvalidDataException("ROC selfcheck failed.");
    }
}
