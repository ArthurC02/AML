using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal sealed record LayerObservation(string[] Levels, decimal Points, double NameFrequency, double OtherNameFrequency,
    double NationalityFrequency, bool? Truth, bool HanRoute = true);

internal static class Layers
{
    private sealed record Residual(LayerObservation Features, string Kind, bool Labelled, bool NameBirth, string[] Groups);
    internal static async Task<object> RunAsync(Dictionary<string, string> options, CancellationToken token)
    {
        string path = options.GetValueOrDefault("parameters", Path.Combine(AppContext.BaseDirectory, "layer-parameters.json"));
        byte[] raw = await File.ReadAllBytesAsync(path, token);
        using var config = JsonDocument.Parse(raw);
        var cfg = config.RootElement;
        var digest = Convert.ToHexStringLower(SHA256.HashData(raw));
        int Number(string key, string setting) => options.TryGetValue(key, out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : cfg.GetProperty(setting).GetInt32();
        int seed = Number("seed", "regressionSeed"), cases = Number("cases", "cases"), profiles = Number("profiles", "profiles");
        bool fit = !options.ContainsKey("model");
        string source = options.GetValueOrDefault("source", "world");
        string? table = options.GetValueOrDefault("table");
        int reg = cfg.GetProperty("regressionSeed").GetInt32();
        if (fit && (source != "world" || seed != reg || table is not null)) throw new ArgumentException("Transfer requires a frozen regression model.");
        using var saved = fit ? null : JsonDocument.Parse(await File.ReadAllBytesAsync(options["model"], token));
        var training = saved?.RootElement ?? default;
        if (!fit && (training.GetProperty("mode").GetString() != "fit" || training.GetProperty("parameterSha256").GetString() != digest ||
            training.GetProperty("seed").GetInt32() != reg || training.GetProperty("source").GetString() != "world"))
            throw new InvalidDataException("Expected matching regression parameters.");
        IReadOnlyList<FunnelPopulation> populations = source switch
        {
            "world" => [FunnelData.World(cases, profiles, seed, table)],
            "ofac" when table is null => await OpenData.FunnelAsync(Number("targets", "ofacTargets"), seed,
                options.GetValueOrDefault("work"), options.GetValueOrDefault("out"), token),
            _ => throw new ArgumentException("Invalid layers population.")
        };
        // Regenerate the unlabelled regression population for frequency lookup on transfers.
        // This keeps customer and list names out of the saved model.
        var trainingPopulation = fit ? populations[0] : FunnelData.World(training.GetProperty("cases").GetInt32(), training.GetProperty("profiles").GetInt32(), reg);
        var frequencies = new Frequencies(trainingPopulation, cfg);
        var caps = cfg.GetProperty("capCurve").Deserialize<int[]>()!;
        var stages = new LayerStages(cfg, caps);
        var residuals = new List<Residual>();
        var retained = new List<LayerObservation>();
        var excluded = cfg.GetProperty("unfindableKinds").EnumerateArray().Select(v => v.GetString()!).ToHashSet(StringComparer.Ordinal);
        var gates = cfg.GetProperty("gates");
        var target = gates.GetProperty("l4Error").GetDecimal();
        var calibration = gates.GetProperty("ece").GetDouble();
        int knownMatches = 0, known = 0;
        foreach (var population in populations)
        {
            var lookup = population.Profiles.ToDictionary(p => p.ProfileKey);
            LayerScreen.Run(population, cfg, (query, pairs, timing) =>
            {
                var unavailable = query.Own.Where(k => k.Value == true && excluded.Contains(query.Kind) &&
                    !LayerScreen.HasNameOrDocument(query, lookup[k.Key], cfg)).Select(k => k.Key).ToHashSet(StringComparer.Ordinal);
                stages.Add(query, pairs, unavailable, source == "world", lookup.Count, timing);
                var groups = LayerStages.Groups(query);
                foreach (var p in pairs.Where(p => p.Levels.Length > 0))
                {
                    bool own = query.Own.TryGetValue(p.Key, out var same);
                    bool labelled = own || source == "world";
                    bool? truth = own ? same : labelled ? false : null;
                    var features = frequencies.Read(query.Subject, lookup[p.Key], p, truth);
                    retained.Add(features);
                    if (truth.HasValue) known++;
                    if (truth == true) knownMatches++;
                    if (p.Direct == "REVIEW") residuals.Add(new(features, query.Kind, labelled, p.NameBirth, groups));
                }
            }, token);
        }
        var fitWatch = Stopwatch.StartNew();
        var model = fit ? LayerFormula.Fit(residuals.Select(r => r.Features).ToArray(), cfg, retained) : LayerFormula.Restore(training.GetProperty("model"), cfg);
        Console.WriteLine($"l4_fit_seconds\t{fitWatch.Elapsed.TotalSeconds:F3}");
        var thresholds = new Dictionary<string, LayerThresholds>();
        var formulas = new Dictionary<string, object>();
        var summaries = new Dictionary<string, (double Decided, long Wrong)>();
        foreach (string name in LayerFormula.Names)
        {
            token.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var rows = residuals.Select(r =>
            {
                var (score, probability) = model.Score(name, r.Features);
                return new LayerScored(score, probability, r.Features.Truth, r.Labelled, r.Kind, r.NameBirth, name == "B-veto" && LayerFormula.Veto(r.Features));
            }).ToArray();
            Console.WriteLine($"l4_scoring_ms\t{name}\t{watch.Elapsed.TotalMilliseconds:F3}");
            var frozen = fit ? null : training.GetProperty("thresholds").GetProperty(name).Deserialize<LayerThresholds>(JsonSerializerOptions.Web);
            var (report, cuts) = LayerMetrics.Evaluate(rows, frozen, fit, target, calibration);
            thresholds.Add(name, cuts);
            var byGroup = EndToEnd(stages, residuals, rows, cuts, calibration, target, out var decided, out var wrong);
            summaries.Add(name, (decided, wrong));
            formulas.Add(name, new { metrics = report, groups = byGroup });
        }
        return new
        {
            source,
            seed,
            cases = populations.Sum(p => p.Queries.Count),
            profiles = populations[0].Profiles.Count,
            mode = fit ? "fit" : "frozen",
            parameterSha256 = digest,
            tableSha256 = table is null ? null : Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(table, token))),
            populations = populations.Select(p => new { profiles = p.Profiles.Count, cases = p.Queries.Count, p.SourceHash, p.PublicationDate }),
            observedLabelledL2Prior = FunnelSample.Ratio(knownMatches, known),
            postL2Pairs = retained.Count,
            postL3Pairs = residuals.Count,
            groups = stages.Report(),
            model = model.Freeze(),
            thresholds,
            formulas,
            ablations = summaries.Where(x => x.Key.StartsWith("B-", StringComparison.Ordinal)).ToDictionary(x => x.Key,
                x => new { targetDecidedRateDelta = x.Value.Decided - summaries["B"].Decided, targetWrongDelta = x.Value.Wrong - summaries["B"].Wrong })
        };
    }

    internal sealed class Frequencies
    {
        private readonly Dictionary<string, int> names, countries;
        private readonly Dictionary<(string, Gender?, bool), double> cache = [];
        private readonly Func<string, Gender?, double?> officialFrequency;
        private readonly int count, statedCountryCount;
        private readonly bool populationNames;
        private readonly double nameFallback, nationalityFallback;
        internal Frequencies(FunnelPopulation training, JsonElement settings, Func<string, Gender?, double?>? official = null, bool populationNames = false, bool corrected = false)
        {
            this.populationNames = populationNames;
            officialFrequency = official ?? LayerScreen.TaiwanNameFrequency;
            var records = training.Profiles.Select(p => (p.Names, Countries: p.Citizenship)).Concat(
                training.Queries.Select(q => (q.Subject.Names, Countries: q.Subject.Nationalities))).ToArray();
            count = records.Length;
            statedCountryCount = corrected ? training.Profiles.Count(p => p.Citizenship.Count > 0) : count;
            names = records.SelectMany(r => r.Names.Distinct(StringComparer.OrdinalIgnoreCase)).CountBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
            countries = (corrected ? training.Profiles.Select(p => p.Citizenship) : records.Select(r => r.Countries))
                .SelectMany(values => values.Distinct()).CountBy(c => c).ToDictionary();
            var formula = settings.GetProperty("formula");
            nameFallback = formula.GetProperty("referenceNameFrequency").GetDouble();
            nationalityFallback = formula.GetProperty("fields").GetProperty("nationality").GetProperty("agree")[1].GetDouble();
        }
        private double Name(string value, Gender? gender, IReadOnlyList<string> citizenship)
        {
            bool taiwan = citizenship.Contains("TW");
            var key = (value, gender, taiwan);
            if (!cache.TryGetValue(key, out double frequency))
            {
                var official = populationNames || taiwan ? officialFrequency(value, gender) : null;
                cache[key] = frequency = official is > 0 ? official.Value : populationNames ? nameFallback : names.TryGetValue(value, out int n) ? (double)n / count : nameFallback;
            }
            return frequency;
        }
        internal LayerObservation Read(ScreenedSubject customer, SourceProfile profile, LayerPair pair, bool? truth, bool symmetricFallback = false, bool hanA = true, bool hanB = true)
        {
            var agreed = customer.Nationalities.Intersect(profile.Citizenship).ToArray();
            var nationality = agreed.Length > 0 ? agreed : customer.Nationalities.Concat(profile.Citizenship);
            double share = nationality.Select(n => countries.TryGetValue(n, out int v) ? (double)v / statedCountryCount : nationalityFallback).DefaultIfEmpty(nationalityFallback).Max();
            double a = hanA ? Name(pair.CustomerName, customer.Gender, customer.Nationalities) : nameFallback;
            double b = hanB ? Name(pair.ProfileName, profile.Gender, profile.Citizenship) : nameFallback;
            if (symmetricFallback && pair.Levels[0] == "exact" &&
                (!hanA || !hanB || !customer.Nationalities.Contains("TW") || !profile.Citizenship.Contains("TW") ||
                officialFrequency(pair.CustomerName, customer.Gender) is not > 0 || officialFrequency(pair.ProfileName, profile.Gender) is not > 0))
                a = Math.Max(a, b);
            return new(pair.Levels, pair.Points, a, b, share, truth, hanA && hanB);
        }
    }


    private sealed class Summary(long[][] initial)
    {
        internal readonly long[][] Zero = initial, Target = initial.Select(r => r.ToArray()).ToArray();
        internal readonly int[] Known = new int[10], Positive = new int[10];
        internal readonly double[] Predicted = new double[10];
        internal readonly int[][] Residual = Enumerable.Range(0, 4).Select(_ => new int[3]).ToArray();
        internal readonly long[][] NameBirth = [new long[3], new long[3]];
        internal void Add(LayerScored row, LayerThresholds cuts)
        {
            int t = LayerStages.Class(row.Truth, row.Labelled);
            int z = LayerStages.Column(LayerMetrics.Decide(row, cuts.Zero)), a = LayerStages.Column(LayerMetrics.Decide(row, cuts.Target));
            Zero[t][1]--; Zero[t][z]++;
            Target[t][1]--; Target[t][a]++;
            NameBirth[row.NameBirth ? 0 : 1][a]++;
            Residual[t][a]++;
            if (t > 1) return;
            int b = Math.Min(9, (int)(row.Probability * 10));
            Known[b]++; Predicted[b] += row.Probability; if (t == 0) Positive[b]++;
        }
    }
    private static Dictionary<string, object> EndToEnd(LayerStages stages, List<Residual> residuals, LayerScored[] rows, LayerThresholds cuts,
        double calibration, decimal errorTarget, out double decided, out long wrong)
    {
        var groups = stages.GroupNames.ToDictionary(k => k, k => new Summary(stages.EndToEnd(k)));
        for (int i = 0; i < rows.Length; i++)
            foreach (var key in residuals[i].Groups) groups[key].Add(rows[i], cuts);
        var all = groups["overall"].Residual;
        decided = all.Sum(r => (double)r[0] + r[2]) / Math.Max(1, rows.Length);
        wrong = all[0][2] + all[1][0] + all[2][0] + all[2][2];
        return groups.ToDictionary(g => g.Key, g =>
        {
            var s = g.Value;
            object Matrix(long[][] c) => new
            {
                same = c[0],
                different = c[1],
                undecidable = c[2],
                unlabelled = c[3],
                decidedRate = FunnelSample.Ratio(c.Sum(r => r[0] + r[2]), c.Sum(r => r.Sum())),
                reviewsPerCase = FunnelSample.Ratio(c.Sum(r => r[1]), stages.Cases(g.Key))
            };
            double? ece = s.Known.Sum() == 0 ? null : s.Predicted.Select((v, i) => Math.Abs(v - s.Positive[i])).Sum() / s.Known.Sum();
            var d = s.Residual;
            double? fmr = FunnelSample.Ratio(d[1][0], d[1].Sum()), fnmr = FunnelSample.Ratio(d[0][2], d[0].Sum());
            return (object)new
            {
                zero = Matrix(s.Zero),
                target = Matrix(s.Target),
                l4 = new
                {
                    ece,
                    calibrationGate = ece is null ? (bool?)null : ece <= calibration,
                    fmr,
                    fnmr,
                    unsafeConclusions = d[2][0] + d[2][2],
                    errorGate = fmr.HasValue && fnmr.HasValue ? fmr <= (double)errorTarget && fnmr <= (double)errorTarget && d[2][0] + d[2][2] == 0 : (bool?)null,
                    nameBirthTarget = s.NameBirth
                }
            };
        });
    }
}
