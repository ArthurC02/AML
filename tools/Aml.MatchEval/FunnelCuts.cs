namespace Aml.MatchEval;

internal sealed class FunnelCuts
{
    private readonly SortedDictionary<decimal, Bin> scores = [];
    private readonly Bin fixedMatch = new(), fixedNoMatch = new();
    private long pairs;

    private readonly record struct Truth(long Same, long Different, long Undecidable)
    {
        public long Total => Same + Different + Undecidable;
        public static Truth operator +(Truth a, Truth b) =>
            new(a.Same + b.Same, a.Different + b.Different, a.Undecidable + b.Undecidable);
        public long Wrong(bool match) => Total - (match ? Same : Different);
    }

    private sealed class Bin
    {
        internal Truth Counts;
        internal readonly Dictionary<string, Truth> Kinds = new(StringComparer.Ordinal);
        internal void Add(string kind, Truth counts)
        {
            Counts += counts;
            Kinds[kind] = Kinds.GetValueOrDefault(kind) + counts;
        }
    }

    internal void Add(decimal score, string fixedDecision, bool? same, string kind, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0) return;
        if (!scores.TryGetValue(score, out var bin)) scores.Add(score, bin = new());
        var target = fixedDecision switch
        {
            "MATCH" => fixedMatch,
            "NO_MATCH" => fixedNoMatch,
            "REVIEW" => bin,
            _ => throw new ArgumentException("Unknown fixed decision.", nameof(fixedDecision))
        };
        target.Add(kind, new(same is true ? count : 0, same is false ? count : 0, same is null ? count : 0));
        pairs += count;
    }

    private sealed record Point(decimal? Cut, Truth Counts, long Right, long Wrong, decimal? Precision,
        double? ErrorUpper95, decimal? DecidedRate);

    private static decimal? Rate(long count, long total) => total == 0 ? null : (decimal)count / total;

    private Point[] Sweep(bool match, Dictionary<(long, long), double> bounds)
    {
        var counts = (match ? fixedMatch : fixedNoMatch).Counts;
        Point Make(decimal? cut)
        {
            long n = counts.Total, wrong = counts.Wrong(match);
            if (n > 0 && !bounds.ContainsKey((wrong, n))) bounds[(wrong, n)] = ErrorUpper95(wrong, n);
            return new(cut, counts, n - wrong, wrong, Rate(n - wrong, n),
                n == 0 ? null : bounds[(wrong, n)], Rate(n, pairs));
        }
        var result = new List<Point> { Make(null) };
        foreach (var (score, bin) in match ? scores.Reverse() : scores.AsEnumerable())
        {
            counts += bin.Counts;
            result.Add(Make(score));
        }
        return [.. result];
    }

    // Both sweeps start at abstain. With k scores, disjoint cuts have i+j <= k.
    // A looser eligible cut always concludes at least as many as a tighter one.
    private static (int Match, int NoMatch)? Best(Point[] matches, Point[] noMatches, decimal ceiling)
    {
        static bool Eligible(Point point, decimal limit) => point.Wrong <= limit * point.Counts.Total;
        (int Match, int NoMatch)? best = null;
        long maxDecided = -1, fewestWrong = long.MaxValue;
        int j = -1;
        for (int i = matches.Length - 1; i >= 0; --i)
        {
            int candidate = matches.Length - 1 - i;
            if (Eligible(noMatches[candidate], ceiling) &&
                (j < 0 || noMatches[candidate].Counts.Total > noMatches[j].Counts.Total)) j = candidate;
            if (j < 0 || !Eligible(matches[i], ceiling)) continue;
            long decided = matches[i].Counts.Total + noMatches[j].Counts.Total;
            long wrong = matches[i].Wrong + noMatches[j].Wrong;
            if (decided > maxDecided || (decided == maxDecided && (wrong < fewestWrong
                || (wrong == fewestWrong && best is { } previous && i + j < previous.Match + previous.NoMatch))))
            {
                maxDecided = decided;
                fewestWrong = wrong;
                best = (i, j);
            }
        }
        return best;
    }

    private static SortedDictionary<string, long> WrongKinds(Bin bin, bool match) =>
        new(bin.Kinds.Where(x => x.Value.Wrong(match) > 0)
            .ToDictionary(x => x.Key, x => x.Value.Wrong(match)), StringComparer.Ordinal);

    private object? Next(Point[] points, int index, int oppositeIndex, bool match)
    {
        if (index + 1 >= points.Length) return null;
        var point = points[index + 1];
        var cut = point.Cut!.Value;
        var added = scores[cut];
        var wrongByKind = WrongKinds(match ? fixedMatch : fixedNoMatch, match);
        foreach (var (score, bin) in scores)
        {
            if (match ? score < cut : score > cut) continue;
            foreach (var (kind, count) in WrongKinds(bin, match))
                wrongByKind[kind] = wrongByKind.GetValueOrDefault(kind) + count;
        }
        return new
        {
            point.Cut,
            overlapsOppositeCut = index + 1 + oppositeIndex >= points.Length,
            point.Wrong,
            wrongByKind,
            addedWrongByKind = WrongKinds(added, match)
        };
    }

    internal (object Report, FunnelCut? Zero, FunnelCut? AtPointOnePercent, FunnelCut? AtOnePercent) Fit()
    {
        Dictionary<(long, long), double> bounds = [];
        var matchCuts = Sweep(true, bounds);
        var noMatchCuts = Sweep(false, bounds);
        var operatingPoints = new List<object>();
        FunnelCut? zero = null, pointOne = null, one = null;
        foreach (var ceiling in new[] { 0m, .001m, .01m })
        {
            var best = Best(matchCuts, noMatchCuts, ceiling);
            if (best is not { } indices)
            {
                operatingPoints.Add(new { ceiling, feasible = false });
                continue;
            }
            var match = matchCuts[indices.Match];
            var noMatch = noMatchCuts[indices.NoMatch];
            var cut = new FunnelCut(match.Cut, noMatch.Cut);
            long decided = match.Counts.Total + noMatch.Counts.Total;
            operatingPoints.Add(new
            {
                ceiling,
                feasible = true,
                cut,
                match,
                noMatch,
                decided,
                decidedRate = Rate(decided, pairs),
                nextLooserMatch = Next(matchCuts, indices.Match, indices.NoMatch, true),
                nextLooserNoMatch = Next(noMatchCuts, indices.NoMatch, indices.Match, false)
            });
            if (ceiling == 0) zero = cut;
            else if (ceiling == .001m) pointOne = cut;
            else one = cut;
        }
        return (new
        {
            pairs,
            matchCuts,
            noMatchCuts,
            fixedWrongMatchByKind = WrongKinds(fixedMatch, true),
            fixedWrongNoMatchByKind = WrongKinds(fixedNoMatch, false),
            operatingPoints
        }, zero, pointOne, one);
    }

    // The one-sided exact limit solves P_p(X <= errors) = .05. At p >= errors/n
    // the terms decrease from errors toward zero; sum their ratios to avoid underflow.
    internal static double ErrorUpper95(long errors, long n)
    {
        if (errors == n) return 1;
        if (errors == 0) return -double.ExpM1(Math.Log(.05) / n);
        double logChoose = LogFactorial(n) - LogFactorial(errors) - LogFactorial(n - errors);
        double low = (double)errors / n, high = 1;
        for (int i = 0; i < 48; ++i)
        {
            double p = (low + high) / 2, odds = (1 - p) / p;
            double sum = 1, term = 1;
            for (long k = errors; k > 0; --k)
            {
                term *= k * odds / (n - k + 1);
                sum += term;
                if (term <= 1e-15 * sum) break;
            }
            double logCdf = logChoose + errors * Math.Log(p) + (n - errors) * double.LogP1(-p) + Math.Log(sum);
            if (logCdf > Math.Log(.05)) low = p;
            else high = p;
        }
        return high;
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
        var fixture = new FunnelCuts();
        fixture.Add(1, "REVIEW", false, "different", 3);
        fixture.Add(2, "REVIEW", false, "different", 1);
        fixture.Add(2, "REVIEW", null, "merged", 1);
        fixture.Add(3, "REVIEW", true, "same", 2);
        fixture.Add(1, "MATCH", true, "document", 1);
        var match = fixture.Sweep(true, []);
        var noMatch = fixture.Sweep(false, []);
        if (!match.Select(p => (p.Right, p.Wrong)).SequenceEqual([(1L, 0L), (3L, 0L), (3L, 2L), (3L, 5L)])
            || !noMatch.Select(p => (p.Right, p.Wrong)).SequenceEqual([(0L, 0L), (3L, 0L), (4L, 1L), (4L, 3L)])
            || fixture.Fit().Zero != new FunnelCut(3, 1)
            || Math.Round(ErrorUpper95(0, 300), 4) != .0099 || Math.Round(ErrorUpper95(3, 1000), 4) != .0077)
            throw new InvalidOperationException("Funnel cut sweep, optimum or confidence limit failed.");
        fixture.Add(2, "NO_MATCH", true, "fixed-conflict", 1);
        if (fixture.Fit().Zero is not null)
            throw new InvalidOperationException("A fixed error must make a zero-error cut infeasible.");
    }
}
