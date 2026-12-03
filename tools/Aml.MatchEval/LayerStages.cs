using System.Text.Json;

namespace Aml.MatchEval;

internal sealed class LayerStages(JsonElement settings, int[] caps, bool legacyBaselines = true)
{
    private readonly string[] baselines = legacyBaselines ? FunnelScreen.Variants : ["current"];
    private readonly string[] curveNames = caps.Select(k => "union" + k).ToArray();
    private static readonly string[] PassNames = Enumerable.Range(1, 5).Select(i => "pass" + i).ToArray();
    private static readonly string[] UniqueNames = Enumerable.Range(1, 5).Select(i => "unique" + i).ToArray();
    private readonly Dictionary<string, Bucket> buckets = new(StringComparer.Ordinal);
    private readonly HashSet<string> errorKinds = settings.GetProperty("oneNameErrorKinds").EnumerateArray()
        .Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
    internal static string[] Groups(FunnelQuery query) => ["overall", "kind/" + query.Kind, "list/" + query.List, query.Edge ? "edge" : "ordinary"];
    internal static int Class(bool? truth, bool labelled) => !labelled ? 3 : FunnelSample.Truth(truth);
    internal static int Column(string decision) => decision switch { "MATCH" => 0, "NO_MATCH" => 2, "REVIEW" => 1, _ => throw new ArgumentException("Unknown decision") };

    private sealed class Route
    {
        internal readonly List<int> Counts = [];
        internal long KeptSame, FindableSame;
    }
    private sealed class Bucket
    {
        internal long Same, Findable, Universe, L1Same, L1Different, L2Same, L2Different;
        internal readonly Dictionary<string, Route> Routes = [];
        internal readonly Dictionary<string, (long All, long Wrong, long Unlabelled)> Rules = [];
        internal readonly long[][] Today = Cells(), Direct = Cells();
        internal readonly double[] Time = new double[3];
        internal int Cases;
    }

    internal static long[][] Cells() => Enumerable.Range(0, 4).Select(_ => new long[4]).ToArray();
    internal void Add(FunnelQuery query, IReadOnlyList<LayerPair> pairs, IReadOnlySet<string> unfindable,
        bool world, int size, double[] times)
    {
        var groups = Groups(query).Select(k =>
        {
            if (!buckets.TryGetValue(k, out var bucket)) buckets[k] = bucket = new Bucket();
            return bucket;
        }).ToArray();
        int same = query.Own.Count(x => x.Value == true);
        var routes = new Dictionary<string, int[]>(StringComparer.Ordinal);
        for (int i = 0; i < 5; i++) { routes.Add(PassNames[i], new int[3]); routes.Add(UniqueNames[i], new int[3]); }
        foreach (var name in baselines) routes.Add(name, new int[3]);
        foreach (var cap in caps) routes.Add("union" + cap, new int[3]);
        int primary = settings.GetProperty("primaryCap").GetInt32();
        var seen = new HashSet<string>(); var seenToday = new HashSet<string>();
        foreach (var pair in pairs)
        {
            bool own = query.Own.TryGetValue(pair.Key, out var truth);
            int t = Class(own ? truth : false, own || world);
            void Count(string name)
            {
                var r = routes[name]; r[0]++;
                if (t == 0) { r[1]++; if (!unfindable.Contains(pair.Key)) r[2]++; }
            }
            for (int i = 0; i < 5; i++)
                if ((pair.Passes & (1 << i)) != 0) { Count(PassNames[i]); if (pair.Passes == (1 << i)) Count(UniqueNames[i]); }
            for (int i = 0; i < baselines.Length; i++)
                if ((pair.Baselines & (1 << i)) != 0) Count(baselines[i]);
            if ((pair.Baselines & 1) != 0)
            {
                if (own) seenToday.Add(pair.Key);
                int col = Column(pair.Today);
                foreach (var b in groups) b.Today[t][col]++;
            }
            if (pair.Passes == 0) continue;
            for (int i = 0; i < caps.Length; i++) if (caps[i] == 0 || pair.Rank <= caps[i]) Count(curveNames[i]);
            if (pair.Rank > primary) continue;
            bool kept = pair.Grade > 0 || pair.Document;
            if (kept && own) seen.Add(pair.Key);
            foreach (var b in groups)
            {
                if (t == 0) b.L1Same++;
                if (t == 1) b.L1Different++;
                if (!kept) continue;
                if (t == 0) b.L2Same++;
                if (t == 1) b.L2Different++;
                int col = Column(pair.Direct);
                b.Direct[t][col]++;
                if (col == 1) continue;
                var (all, wrong, unlabelled) = b.Rules.GetValueOrDefault(pair.Rule);
                b.Rules[pair.Rule] = (all + 1, wrong + (t != 3 && !(t == 0 && col == 0 || t == 1 && col == 2) ? 1 : 0), unlabelled + (t == 3 ? 1 : 0));
            }
        }
        foreach (var b in groups)
        {
            b.Cases++; b.Same += same; b.Findable += same - unfindable.Count; b.Universe += size;
            for (int i = 0; i < 3; i++) b.Time[i] += times[i];
            foreach (var (key, truth) in query.Own)
            {
                int t = Class(truth, true);
                if (!seen.Contains(key)) b.Direct[t][3]++;
                if (!seenToday.Contains(key)) b.Today[t][3]++;
            }
            foreach (var (name, r) in routes)
            {
                if (!b.Routes.TryGetValue(name, out var route)) b.Routes[name] = route = new Route();
                route.Counts.Add(r[0]); route.KeptSame += r[1]; route.FindableSame += r[2];
            }
        }
    }

    internal object Report()
    {
        var gate = settings.GetProperty("gates");
        var report = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var (key, b) in buckets)
        {
            Console.WriteLine($"l1_cap_time_gate\t{key}\t{(b.Time[0] + b.Time[1]) / b.Cases <= gate.GetProperty("l1Ms").GetDouble()}");
            Console.WriteLine($"layer_mean_ms\t{key}\t{string.Join('\t', b.Time.Select(t => (t / b.Cases).ToString("F3", System.Globalization.CultureInfo.InvariantCulture)))}");
            var routes = b.Routes.ToDictionary(x => x.Key, x =>
            {
                var r = x.Value;
                int[] n = r.Counts.Order().ToArray();
                long total = n.Sum(i => (long)i);
                var recall = FunnelSample.Ratio(r.FindableSame, b.Findable);
                int p95 = n[(int)Math.Ceiling(.95 * b.Cases) - 1];
                bool errorKind = key.StartsWith("kind/", StringComparison.Ordinal) && errorKinds.Contains(key[5..]);
                return new
                {
                    kept = total,
                    same = r.KeptSame,
                    findableSame = r.FindableSame,
                    recall,
                    unconditionalRecall = FunnelSample.Ratio(r.KeptSame, b.Same),
                    shareKnownSameAmongReturned = FunnelSample.Ratio(r.KeptSame, total),
                    reduction = 1 - FunnelSample.Ratio(total, b.Universe),
                    mean = n.Average(),
                    median = (n[(n.Length - 1) / 2] + n[n.Length / 2]) / 2.0,
                    p95,
                    max = n[^1],
                    recallGate = recall is null ? (bool?)null : recall >= gate.GetProperty(errorKind ? "l1ErrorKind" : "l1Recall").GetDouble(),
                    burdenGate = p95 <= gate.GetProperty("l1P95").GetInt32()
                };
            });
            var retention = FunnelSample.Ratio(b.L2Same, b.L1Same);
            var removed = FunnelSample.Ratio(b.L1Different - b.L2Different, b.L1Different);
            report[key] = new
            {
                b.Cases,
                b.Same,
                b.Findable,
                unfindable = b.Same - b.Findable,
                routes,
                l2 = new
                {
                    b.L1Same,
                    b.L2Same,
                    b.L1Different,
                    b.L2Different,
                    retention,
                    removed,
                    retentionGate = retention >= gate.GetProperty("l2Retention").GetDouble(),
                    removalGate = removed >= gate.GetProperty("l2Remove").GetDouble()
                },
                l3 = b.Rules.ToDictionary(x => x.Key, x => new
                {
                    x.Value.All,
                    x.Value.Wrong,
                    x.Value.Unlabelled,
                    errorUpper95 = x.Value.All == x.Value.Unlabelled ? (double?)null : FunnelCuts.ErrorUpper95(x.Value.Wrong, x.Value.All - x.Value.Unlabelled)
                }),
                today = b.Today,
                throughL3 = b.Direct
            };
        }
        return report;
    }

    internal IEnumerable<string> GroupNames => buckets.Keys;
    internal long[][] Today(string group) => buckets[group].Today;
    internal long[][] EndToEnd(string group) => buckets[group].Direct.Select(r => r.ToArray()).ToArray();
    internal int Cases(string group) => buckets[group].Cases;
}
