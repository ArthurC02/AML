namespace Aml.MatchEval;

internal sealed record LayerScored(double Score, double Probability, bool? Truth, bool Labelled, string Kind, bool NameBirth, bool Veto = false);
internal sealed record LayerThresholds(FunnelCut? Zero, FunnelCut? Target);

internal static class LayerMetrics
{
    private readonly record struct Counts(int Same, int Different, int Undecidable)
    {
        public int Total => Same + Different + Undecidable;
        public static Counts operator +(Counts a, Counts b) =>
            new(a.Same + b.Same, a.Different + b.Different, a.Undecidable + b.Undecidable);
        public static Counts operator -(Counts a, Counts b) =>
            new(a.Same - b.Same, a.Different - b.Different, a.Undecidable - b.Undecidable);
    }

    private readonly record struct Bin(decimal Score, Counts Counts);
    private readonly record struct RocPoint(decimal? Score, int TruePositive, int FalsePositive);

    internal static string Decide(LayerScored row, FunnelCut? cut) => row.Veto ? "NO_MATCH" : Decide(row.Score, cut);

    internal static string Decide(double score, FunnelCut? cut) => Decide((decimal)score, cut);

    private static string Decide(decimal score, FunnelCut? cut) =>
        cut?.Match is { } high && score >= high ? "MATCH" :
        cut?.NoMatch is { } low && score <= low ? "NO_MATCH" : "REVIEW";

    internal static (object Report, LayerThresholds Thresholds) Evaluate(IReadOnlyList<LayerScored> rows, LayerThresholds? frozen, bool fit,
        decimal errorTarget, double calibrationTarget)
    {
        var bins = new Dictionary<decimal, Counts>();
        var vetoBins = new Dictionary<decimal, Counts>();
        var fixedNoMatch = new Counts();
        var binCounts = new int[10];
        var binPositive = new int[10];
        var binPredicted = new double[10];
        foreach (var row in rows)
        {
            if (!double.IsFinite(row.Score) || !double.IsFinite(row.Probability) || row.Probability is < 0 or > 1)
                throw new ArgumentException("Layer scores must be finite and probabilities between zero and one.");
            if (!row.Labelled) continue;
            var score = (decimal)row.Score;
            var count = row.Truth switch { true => new Counts(1, 0, 0), false => new Counts(0, 1, 0), null => new Counts(0, 0, 1) };
            bins[score] = bins.GetValueOrDefault(score) + count;
            if (row.Veto)
            {
                fixedNoMatch += count;
                vetoBins[score] = vetoBins.GetValueOrDefault(score) + count;
            }
            if (row.Truth is not { } same) continue;
            var b = Math.Min(9, (int)(10 * row.Probability));
            binCounts[b]++;
            if (same) binPositive[b]++;
            binPredicted[b] += row.Probability;
        }
        var levels = bins.OrderBy(x => x.Key).Select(x => new Bin(x.Key, x.Value)).ToArray();
        var adjustable = vetoBins.Count == 0 ? levels : levels.Select(b => new Bin(b.Score, b.Counts - vetoBins.GetValueOrDefault(b.Score)))
            .Where(b => b.Counts.Total > 0).ToArray();
        var prefix = new Counts[adjustable.Length + 1];
        for (int i = 0; i < adjustable.Length; i++) prefix[i + 1] = prefix[i] + adjustable[i].Counts;
        var total = prefix[^1] + fixedNoMatch;
        var thresholds = fit ? new LayerThresholds(Fit(adjustable, prefix, fixedNoMatch, 0), Fit(adjustable, prefix, fixedNoMatch, errorTarget))
            : frozen ?? throw new ArgumentNullException(nameof(frozen));
        var (auc, points) = Roc(levels, total);
        var reliability = Enumerable.Range(0, 10).Select(i => new
        {
            from = i / 10d,
            to = (i + 1) / 10d,
            n = binCounts[i],
            positive = binPositive[i],
            predicted = Rate(binPredicted[i], binCounts[i]),
            observed = Rate(binPositive[i], binCounts[i])
        }).ToArray();
        var ece = Rate(Enumerable.Range(0, 10).Sum(i => Math.Abs(binPredicted[i] - binPositive[i])), total.Same + total.Different);
        return (new
        {
            pairs = rows.Count,
            same = total.Same,
            different = total.Different,
            undecidable = total.Undecidable,
            unlabelled = rows.Count - total.Total,
            auc,
            roc = points,
            reliability,
            ece,
            calibrationGate = ece.HasValue ? ece <= calibrationTarget : (bool?)null,
            zero = OperatingPoint(rows, thresholds.Zero, 0),
            target = OperatingPoint(rows, thresholds.Target, (double)errorTarget)
        }, thresholds);
    }

    // Prefix i is the first i distinct scores. For a fixed NO_MATCH prefix, the largest disjoint
    // eligible MATCH suffix is optimal: both its coverage and its error count are monotone.
    private static FunnelCut? Fit(Bin[] levels, Counts[] prefix, Counts fixedNoMatch, decimal target)
    {
        var adjustable = prefix[^1];
        var total = adjustable + fixedNoMatch;
        if (fixedNoMatch.Undecidable > 0 || fixedNoMatch.Same > target * total.Same) return null;
        int n = levels.Length, lowerMatch = n;
        while (total.Different > 0 && lowerMatch > 0)
        {
            var counts = adjustable - prefix[lowerMatch - 1];
            if (counts.Undecidable > 0 || counts.Different > target * total.Different) break;
            lowerMatch--;
        }
        int bestLow = 0, bestHigh = n, bestCoverage = -1, fewestErrors = int.MaxValue;
        for (int low = 0; low <= n; low++)
        {
            var noMatch = fixedNoMatch + prefix[low];
            if (low > 0 && (total.Same == 0 || noMatch.Undecidable > 0 || noMatch.Same > target * total.Same)) break;
            int high = Math.Max(low, lowerMatch);
            var match = adjustable - prefix[high];
            int coverage = match.Total + noMatch.Total, errors = match.Different + noMatch.Same;
            if (coverage > bestCoverage || coverage == bestCoverage && errors < fewestErrors)
                (bestLow, bestHigh, bestCoverage, fewestErrors) = (low, high, coverage, errors);
        }
        return new(bestHigh == n ? null : levels[bestHigh].Score, bestLow == 0 ? null : levels[bestLow - 1].Score);
    }

    private static (double? Auc, IReadOnlyList<RocPoint> Points) Roc(Bin[] levels, Counts total)
    {
        var points = new List<RocPoint> { new(null, 0, 0) };
        double twiceArea = 0;
        int positive = 0, negative = 0;
        for (int i = levels.Length - 1; i >= 0; i--)
        {
            var bin = levels[i];
            if (bin.Counts.Same + bin.Counts.Different == 0) continue;
            twiceArea += (2d * positive + bin.Counts.Same) * bin.Counts.Different;
            positive += bin.Counts.Same;
            negative += bin.Counts.Different;
            // Interior collinear points have exactly the same ROC segment and trapezoid area.
            if (points.Count >= 2)
            {
                var a = points[^2];
                var b = points[^1];
                if ((long)(b.TruePositive - a.TruePositive) * bin.Counts.Different ==
                    (long)(b.FalsePositive - a.FalsePositive) * bin.Counts.Same)
                    points.RemoveAt(points.Count - 1);
            }
            points.Add(new(bin.Score, positive, negative));
        }
        return (Rate(twiceArea, 2d * total.Same * total.Different), points);
    }

    private static double? Rate(double n, double d) => d == 0 ? null : n / d;

    private static object OperatingPoint(IReadOnlyList<LayerScored> rows, FunnelCut? cut, double target)
    {
        if (cut?.Match <= cut?.NoMatch) throw new InvalidDataException("Layer decision thresholds overlap.");
        int[][] confusion = [new int[3], new int[3], new int[3], new int[3]];
        int[][] nameBirth = [new int[3], new int[3]];
        foreach (var row in rows)
        {
            int decision = Decide(row, cut) switch { "MATCH" => 0, "NO_MATCH" => 2, _ => 1 };
            int truth = row.Labelled ? row.Truth switch { true => 0, false => 1, null => 2 } : 3;
            confusion[truth][decision]++;
            nameBirth[row.NameBirth ? 0 : 1][decision]++;
        }
        int same = confusion[0].Sum(), different = confusion[1].Sum(), undecidable = confusion[2].Sum();
        int falseMatches = confusion[1][0], falseNonmatches = confusion[0][2];
        int unsafeConclusions = undecidable - confusion[2][1];
        var fmr = Rate(falseMatches, different);
        var fnmr = Rate(falseNonmatches, same);
        return new
        {
            cut,
            confusion = new { same = confusion[0], different = confusion[1], undecidable = confusion[2], unlabelled = confusion[3] },
            decidedRate = Rate(rows.Count - confusion.Sum(r => r[1]), rows.Count),
            labelledDecidedRate = Rate(same + different + undecidable - confusion.Take(3).Sum(r => r[1]), same + different + undecidable),
            falseMatchRate = fmr,
            falseNonmatchRate = fnmr,
            falseMatchUpper95 = different > 0 ? FunnelCuts.ErrorUpper95(falseMatches, different) : (double?)null,
            falseNonmatchUpper95 = same > 0 ? FunnelCuts.ErrorUpper95(falseNonmatches, same) : (double?)null,
            wrongConclusions = falseMatches + falseNonmatches + unsafeConclusions,
            unsafeConclusions,
            gate = fmr.HasValue && fnmr.HasValue ? fmr <= target && fnmr <= target && unsafeConclusions == 0 : (bool?)null,
            nameBirth = new { ruleMatches = nameBirth[0], others = nameBirth[1] },
            matchBoundary = Boundary(rows, cut?.Match, true),
            noMatchBoundary = Boundary(rows, cut?.NoMatch, false)
        };
    }

    private static object Boundary(IReadOnlyList<LayerScored> rows, decimal? cut, bool match)
    {
        // Orient both boundaries toward MATCH: the minimum score inside and maximum outside are nearest.
        decimal? inside = null, outside = null;
        var insideKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var outsideKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.Veto || !row.Labelled || row.Truth == match) continue;
            decimal score = (decimal)row.Score;
            bool concluded = cut.HasValue && (match ? score >= cut : score <= cut);
            var nearest = concluded ? inside : outside;
            var kinds = concluded ? insideKinds : outsideKinds;
            bool preferLower = match == concluded;
            if (!nearest.HasValue || (preferLower ? score < nearest : score > nearest))
            {
                kinds.Clear();
                if (concluded) inside = score; else outside = score;
            }
            else if (score != nearest) continue;
            kinds[row.Kind] = kinds.GetValueOrDefault(row.Kind) + 1;
        }
        return new { nearestWrongConcluded = new { score = inside, kinds = insideKinds }, nearestWrongIfRelaxed = new { score = outside, kinds = outsideKinds } };
    }

    internal static void SelfCheck()
    {
        LayerScored[] rows = [
            new(1, .1, false, true, "different", false), new(2, .3, false, true, "tie", false),
            new(2, .3, true, true, "tie", false), new(3, .8, true, true, "same", true),
            new(4, .9, null, false, "unlabelled", false)];
        var (report, thresholds) = Evaluate(rows, null, true, .001m, .05);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(report);
        var transferred = Evaluate([.. rows, new(3, .8, null, true, "undecidable", false)], thresholds, false, .001m, .05);
        var transfer = System.Text.Json.JsonSerializer.SerializeToElement(transferred.Report).GetProperty("zero");
        // One erroneous MATCH among 1,000 different persons (but one in two MATCH decisions).
        LayerScored[] rare = [.. Enumerable.Repeat(rows[0], 999), rows[3], rows[3] with { Truth = false }];
        var rareThresholds = Evaluate(rare, null, true, .001m, .05).Thresholds;
        LayerScored[] fixedError = [.. rows, rows[3] with { Veto = true }];
        var vetoFit = Evaluate(fixedError, null, true, .001m, .05);
        var vetoZero = System.Text.Json.JsonSerializer.SerializeToElement(vetoFit.Report).GetProperty("zero");
        var vetoTransfer = Evaluate(fixedError, thresholds, false, .001m, .05);
        var frozenZero = System.Text.Json.JsonSerializer.SerializeToElement(vetoTransfer.Report).GetProperty("zero");
        // The fixed error consumes the entire allowance; the other 999 same persons are the denominator too.
        LayerScored[] vetoRare = [.. Enumerable.Repeat(rows[3], 999), rows[3] with { Veto = true }, rows[0]];
        var vetoAllowance = Evaluate(vetoRare, null, true, .001m, .05).Thresholds;
        if (thresholds.Zero != new FunnelCut(3, 1) || json.GetProperty("auc").GetDouble() != .875 ||
            Math.Abs(json.GetProperty("ece").GetDouble() - .175) > 1e-12 ||
            json.GetProperty("zero").GetProperty("confusion").GetProperty("unlabelled")[0].GetInt32() != 1 ||
            transfer.GetProperty("unsafeConclusions").GetInt32() != 1 || transfer.GetProperty("gate").GetBoolean() ||
            transferred.Thresholds != thresholds || rareThresholds.Zero != new FunnelCut(null, 1) ||
            rareThresholds.Target != new FunnelCut(3, 1) || vetoFit.Thresholds != new LayerThresholds(null, null) ||
            vetoZero.GetProperty("wrongConclusions").GetInt32() != 1 || frozenZero.GetProperty("wrongConclusions").GetInt32() != 1 ||
            vetoAllowance != new LayerThresholds(null, new FunnelCut(3, 1)))
            throw new InvalidOperationException("Layer cut, AUC, calibration or transfer mismatch.");
    }
}
