using System.Globalization;
using System.Text.Json;

namespace Aml.MatchEval;

internal static class Funnel
{
    private const int Regression = 20261202;
    private static readonly string[] Orders = ["score", "rules-first", "birth-scored"];
    private sealed record Frozen(string Screening, string Order, FunnelCut? Cut, FunnelCut? AtPointOnePercent, FunnelCut? AtOnePercent);

    internal static async Task<object> RunAsync(Dictionary<string, string> options, CancellationToken token)
    {
        int Number(string name, int fallback) => options.TryGetValue(name, out var s) ? int.Parse(s, CultureInfo.InvariantCulture) : fallback;
        var source = options.GetValueOrDefault("source", "world");
        int seed = Number("seed", Regression), cases = Number("cases", 10000), profiles = Number("profiles", 50000);
        bool fitting = source == "world" && seed == Regression && !options.ContainsKey("cuts");
        Dictionary<(string, string), Frozen> frozen = [];
        if (!fitting)
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(options["cuts"], token));
            var fit = doc.RootElement;
            if (fit.GetProperty("schema").GetInt32() != 1 || fit.GetProperty("mode").GetString() != "fit" ||
                fit.GetProperty("source").GetString() != "world" || fit.GetProperty("seed").GetInt32() != Regression)
                throw new InvalidDataException("Expected a regression fit.");
            frozen = fit.GetProperty("frozenCuts").Deserialize<Frozen[]>(JsonSerializerOptions.Web)!
                .ToDictionary(p => (p.Screening, p.Order));
            if (frozen.Count != Orders.Length * FunnelScreen.Variants.Length ||
                FunnelScreen.Variants.Any(v => Orders.Any(o => !frozen.ContainsKey((v, o)))))
                throw new InvalidDataException("Incomplete frozen cuts.");
        }
        IReadOnlyList<FunnelPopulation> populations = source switch
        {
            "world" => [FunnelData.World(cases, profiles, seed)],
            "ofac" => await OpenData.FunnelAsync(Number("targets", 100), seed, options.GetValueOrDefault("work"), options.GetValueOrDefault("out"), token),
            _ => throw new FormatException("Unknown funnel source.")
        };
        var sample = new FunnelSample();
        foreach (var population in populations) FunnelScreen.Run(population, (query, hits, times) => sample.Add(query, hits, times, source == "world"), token);
        var report = new List<object>();
        var policies = new List<Frozen>();
        for (int v = 0; v < FunnelScreen.Variants.Length; v++)
        {
            token.ThrowIfCancellationRequested();
            string screening = FunnelScreen.Variants[v];
            var bins = sample.Bins.Where(b => (b.Key.Membership & (1 << v)) != 0).ToArray();
            var all = new FunnelStage();
            foreach (var stages in sample.Stages.Values) all.Merge(stages[v]);
            Console.WriteLine($"search_mean_us\t{screening}\t{all.Microseconds / (double)all.Counts.Count:F1}");
            var results = new List<object>();
            foreach (var order in Orders)
            {
                object? sweep = null;
                FunnelCut? zero, pointOne, one;
                if (fitting)
                {
                    var fit = new FunnelCuts();
                    foreach (var (b, n) in bins)
                        fit.Add(b.Score, Fixed(b, order), b.Truth switch { 0 => true, 1 => false, _ => null }, b.Group.Kind, n);
                    (sweep, zero, pointOne, one) = fit.Fit();
                }
                else
                {
                    var saved = frozen[(screening, order)];
                    (zero, pointOne, one) = (saved.Cut, saved.AtPointOnePercent, saved.AtOnePercent);
                }
                policies.Add(new(screening, order, zero, pointOne, one));
                results.Add(new
                {
                    order,
                    zero,
                    sweep,
                    fixedOnlyDiagnostic = zero is null,
                    outcome = Outcomes(sample, v, bins, order, zero),
                    atPointOnePercent = pointOne is null ? null : Overall(sample, v, bins, order, pointOne),
                    atOnePercent = one is null ? null : Overall(sample, v, bins, order, one)
                });
            }
            report.Add(new
            {
                screening,
                stage1 = all.Summary(),
                today = v == 0 ? Outcomes(sample, v, bins, "rules-first", null) : null,
                stage1ByKind = sample.Stages.GroupBy(x => x.Key.Kind).Select(g =>
                {
                    var stage = new FunnelStage();
                    foreach (var row in g) stage.Merge(row.Value[v]);
                    return new { kind = g.Key, measures = stage.Summary() };
                }).ToArray(),
                results
            });
        }
        return new
        {
            schema = 1,
            source,
            seed,
            mode = fitting ? "fit" : "frozen",
            populations = populations.Select(p => new { profiles = p.Profiles.Count, cases = p.Queries.Count, p.PublicationDate, p.SourceHash }),
            columns = new[] { "MATCH", "REVIEW", "NO_MATCH", "MISSED" },
            frozenCuts = policies,
            variants = report
        };
    }

    private static string Fixed(FunnelBin b, string order) => order == "score" || order == "birth-scored" && b.BirthOnly ? "REVIEW" : b.Decision;
    private static int Decision(FunnelBin b, string order, FunnelCut? cut) =>
        Fixed(b, order) switch
        {
            "MATCH" => 0,
            "NO_MATCH" => 2,
            _ when b.Score >= cut?.Match => 0,
            _ when b.Score <= cut?.NoMatch => 2,
            _ => 1
        };
    private static object Overall(FunnelSample sample, int v, KeyValuePair<FunnelBin, int>[] bins, string order, FunnelCut cut)
    {
        var matrix = new FunnelMatrix();
        int cases = 0;
        foreach (var stages in sample.Stages.Values)
        {
            var stage = stages[v];
            cases += stage.Counts.Count;
            for (int t = 0; t < 3; t++) matrix.Add(t, 3, 0, stage.Expected[t] - stage.Found[t]);
        }
        foreach (var (b, n) in bins) matrix.Add(b.Truth, Decision(b, order, cut), b.Score, n);
        return matrix.Report(cases);
    }
    private static object Outcomes(FunnelSample sample, int v, KeyValuePair<FunnelBin, int>[] bins, string order, FunnelCut? cut)
    {
        var total = new FunnelMatrix();
        var groups = new Dictionary<string, FunnelMatrix>(StringComparer.Ordinal);
        var cases = new Dictionary<string, int>(StringComparer.Ordinal);
        string[] Keys(FunnelGroup g) => ["kind/" + g.Kind, "list/" + g.List, g.Edge ? "edge" : "ordinary"];
        var labels = sample.Stages.Keys.ToDictionary(g => g, Keys);
        foreach (var (g, stages) in sample.Stages)
        {
            var stage = stages[v];
            foreach (var k in labels[g])
            {
                cases[k] = cases.GetValueOrDefault(k) + stage.Counts.Count;
                groups.TryAdd(k, new FunnelMatrix());
            }
            for (int t = 0; t < 3; t++)
            {
                var n = stage.Expected[t] - stage.Found[t];
                total.Add(t, 3, 0, n);
                foreach (var k in labels[g]) groups[k].Add(t, 3, 0, n);
            }
        }
        var ownByKind = new Dictionary<string, FunnelMatrix>();
        foreach (var (g, stages) in sample.Stages)
        {
            if (!ownByKind.TryGetValue(g.Kind, out var m)) ownByKind[g.Kind] = m = new FunnelMatrix();
            for (int t = 0; t < 3; t++) m.Add(t, 3, 0, stages[v].Expected[t] - stages[v].Found[t]);
        }
        foreach (var (b, n) in bins)
        {
            int decision = Decision(b, order, cut);
            total.Add(b.Truth, decision, b.Score, n);
            foreach (var k in labels[b.Group]) groups[k].Add(b.Truth, decision, b.Score, n);
            if (b.Own) ownByKind[b.Group.Kind].Add(b.Truth, decision, b.Score, n);
        }
        return new
        {
            overall = total.Report(sample.Stages.Values.Sum(s => s[v].Counts.Count)),
            breakdown = groups.ToDictionary(x => x.Key, x => x.Value.Report(cases[x.Key])),
            ownByKind = ownByKind.ToDictionary(x => x.Key, x => x.Value.Report(cases["kind/" + x.Key]))
        };
    }
}
