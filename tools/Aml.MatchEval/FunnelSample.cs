using System.Text.Json.Serialization;

namespace Aml.MatchEval;

internal sealed record FunnelGroup(string Kind, string List, bool Edge);
internal sealed record FunnelBin(FunnelGroup Group, int Truth, decimal Score, string Decision, bool BirthOnly, int Membership, bool Own);

internal sealed class FunnelStage
{
    internal readonly List<int> Counts = [];
    internal readonly long[] Expected = new long[3], Found = new long[3];
    internal long Microseconds;
    internal object Summary()
    {
        var ordered = Counts.Order().ToArray();
        return new
        {
            cases = ordered.Length,
            same = Expected[0],
            retrievedSame = Found[0],
            recall = FunnelSample.Ratio(Found[0], Expected[0]),
            mean = ordered.Average(),
            median = (ordered[(ordered.Length - 1) / 2] + ordered[ordered.Length / 2]) / 2.0,
            p95 = ordered[(int)Math.Ceiling(ordered.Length * .95) - 1],
            max = ordered[^1]
        };
    }
    internal void Merge(FunnelStage other)
    {
        Counts.AddRange(other.Counts);
        Microseconds += other.Microseconds;
        for (int t = 0; t < 3; t++) { Expected[t] += other.Expected[t]; Found[t] += other.Found[t]; }
    }
}

internal sealed class FunnelSample
{
    internal readonly Dictionary<FunnelBin, int> Bins = [];
    internal readonly Dictionary<FunnelGroup, FunnelStage[]> Stages = [];
    internal static double? Ratio(long n, long total) => total == 0 ? null : (double)n / total;
    internal static int Truth(bool? same) => same switch { true => 0, false => 1, _ => 2 };
    internal void Add(FunnelQuery query, IReadOnlyList<FunnelHit> hits, int[] times, bool constructedWorld)
    {
        var group = new FunnelGroup(query.Kind, query.List, query.Edge);
        if (!Stages.TryGetValue(group, out var stages))
            Stages[group] = stages = FunnelScreen.Variants.Select(_ => new FunnelStage()).ToArray();
        var counts = new int[stages.Length];
        foreach (var hit in hits)
        {
            bool own = query.Own.ContainsKey(hit.Key);
            int truth = own || constructedWorld ? Truth(hit.Same) : 3;
            var bin = new FunnelBin(group, truth, hit.Score, hit.Decision, hit.BirthOnly, hit.Membership, own);
            Bins[bin] = Bins.GetValueOrDefault(bin) + 1;
            for (int v = 0; v < stages.Length; v++)
                if ((hit.Membership & (1 << v)) != 0)
                {
                    counts[v]++;
                    if (own) stages[v].Found[truth]++;
                }
        }
        for (int v = 0; v < stages.Length; v++)
        {
            var stage = stages[v];
            stage.Counts.Add(counts[v]);
            stage.Microseconds += times[v];
            foreach (var same in query.Own.Values) stage.Expected[Truth(same)]++;
        }
    }
}

internal sealed class FunnelMatrix
{
    // Truth rows: same, different, undecidable. Decision columns: match, review, no-match, missed.
    private static readonly int[] Ascending = [2, 1, 0];
    private readonly long[][] cells = [new long[4], new long[4], new long[4], new long[4]];
    private readonly Dictionary<decimal, long[]> scores = [];
    internal void Add(int truth, int decision, decimal score, long n)
    {
        cells[truth][decision] += n;
        if (truth >= 2 || decision == 3) return;
        if (!scores.TryGetValue(score, out var pair)) scores[score] = pair = new long[2];
        pair[truth] += n;
    }
    private static double? Auc(IEnumerable<long[]> ascending)
    {
        long same = 0, different = 0;
        double wins = 0;
        foreach (var bin in ascending)
        {
            wins += bin[0] * (different + .5 * bin[1]);
            same += bin[0]; different += bin[1];
        }
        return same == 0 || different == 0 ? null : wins / ((double)same * different);
    }
    private sealed record MatrixReport(long[] Same, long[] Different, long[] Undecidable, double? DecidedRate,
        double? ReviewsPerCase, double? ScoreAuc, double? DecisionAuc, double? RetrievedScoreAuc, double? RetrievedDecisionAuc,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long[]? Unlabelled);

    internal object Report(int cases)
    {
        long total = cells.Sum(row => row.Sum()), reviews = cells.Sum(row => row[1]);
        var rank = Ascending.Select(i => new[] { cells[0][i], cells[1][i] });
        var byScore = scores.OrderBy(x => x.Key).Select(x => x.Value);
        long[] missed = [cells[0][3], cells[1][3]];
        return new MatrixReport(cells[0], cells[1], cells[2],
            FunnelSample.Ratio(cells.Sum(row => row[0] + row[2]), total), FunnelSample.Ratio(reviews, cases),
            Auc(byScore.Prepend(missed)), Auc(rank.Prepend(missed)), Auc(byScore), Auc(rank),
            cells[3].Sum() == 0 ? null : cells[3]);
    }
}
