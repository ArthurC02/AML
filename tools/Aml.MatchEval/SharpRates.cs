using System.Text.Json.Serialization;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    internal sealed record PooledLevel(string[] Levels, int Same, int Different, double SameRate, double DifferentRate, double Ratio)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public RatioInterval? Interval { get; init; }
    }
    internal sealed record RatioInterval(double RawRatio, double Low, double? High);
    internal sealed record RateField(int SameObserved, int DifferentObserved, Dictionary<string, int[]> Raw, PooledLevel[] Groups);
    internal sealed record SharpRates(int PairsPerClass, RateField[] Independent, RateField[] Underlying)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Corrected { get; init; }
    }
    internal sealed class SharpSample(bool corrected = false)
    {
        private const int Target = 20000;
        private readonly List<string[]>[] pairs = [[], []];
        internal bool Complete => pairs.All(p => p.Count == Target);
        internal void Add(int truth, string[] levels)
        {
            if (truth is 0 or 1 && pairs[truth].Count < Target) pairs[truth].Add(levels);
        }

        internal SharpRates Finish()
        {
            if (!Complete) throw new InvalidDataException("Incomplete sharp evidence sample.");
            if (corrected) return new(Target, FitCorrected(pairs), []) { Corrected = true };
            var independent = Fit(pairs);
            var ratios = Lookup(independent);
            var grouped = pairs.Select(rows => rows.Select(r => Underlying(r, ratios)).ToList()).ToArray();
            return new(Target, independent, Fit(grouped));
        }

        private static RateField[] FitCorrected(List<string[]>[] sample)
        {
            return Enumerable.Range(0, sample[0][0].Length).Select(field =>
            {
                var raw = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
                for (int truth = 0; truth < 2; truth++)
                    foreach (var row in sample[truth])
                    {
                        if (!raw.TryGetValue(row[field], out var counts)) raw.Add(row[field], counts = new int[2]);
                        counts[truth]++;
                    }
                var levels = raw.Where(p => p.Key != "missing").ToArray();
                int same = levels.Sum(p => p.Value[0]), different = levels.Sum(p => p.Value[1]);
                var groups = levels.Select(level =>
                {
                    int a = level.Value[0], b = level.Value[1];
                    double p = (a + .5) / (same + .5 * levels.Length), q = (b + .5) / (different + .5 * levels.Length);
                    var (low, high) = ScoreCalibration.RatioLimits(a, same, b, different);
                    int sign = SharpSign(level.Key);
                    double ratio = sign > 0 && low > 1 || sign < 0 && high < 1 ? p / q : 1;
                    if (Math.Sign(ratio - 1) != sign) ratio = 1;
                    return new PooledLevel([level.Key], a, b, p, q, ratio) { Interval = new(p / q, low, high) };
                }).ToArray();
                return new RateField(same, different, raw.ToDictionary(), groups);
            }).ToArray();
        }

        private static RateField[] Fit(List<string[]>[] pairs) => Enumerable.Range(0, pairs[0][0].Length).Select(i =>
        {
            Dictionary<string, int[]> raw = [];
            for (int truth = 0; truth < 2; truth++)
                foreach (var row in pairs[truth])
                {
                    if (!raw.TryGetValue(row[i], out var counts)) raw.Add(row[i], counts = new int[2]);
                    counts[truth]++;
                }
            var comparable = raw.Where(p => p.Key != "missing").OrderBy(p => (p.Value[0] + .5) / (p.Value[1] + .5))
                .ThenBy(p => p.Key, StringComparer.Ordinal).ToArray();
            int same = comparable.Sum(p => p.Value[0]), different = comparable.Sum(p => p.Value[1]);
            List<List<string>> buckets = [];
            List<string> pending = [];
            int a = 0, b = 0;
            foreach (var (key, counts) in comparable)
            {
                pending.Add(key);
                a += counts[0];
                b += counts[1];
                if (a < 200 || b < 200) continue;
                buckets.Add(pending);
                pending = [];
                a = b = 0;
            }
            if (buckets.Count > 0) buckets[^1].AddRange(pending);
            var groups = buckets.Select(g =>
            {
                int n = g.Sum(k => raw[k][0]), m = g.Sum(k => raw[k][1]);
                double p = (n + .5) / (same + .5 * buckets.Count), q = (m + .5) / (different + .5 * buckets.Count);
                return new PooledLevel([.. g], n, m, p, q, p / q);
            }).ToArray();
            return new RateField(same, different, raw, groups);
        }).ToArray();
    }

    private static void CheckSharpRates()
    {
        var date = new DateOnly(2026, 12, 1);
        if (!CalendarGap(new(1980, 3, 7), new(1991, 3, 7), date) ||
            CalendarGap(new(1980, 3, 7), new(1991, 7, 3), date) || CalendarGap(new(1980), new(1991), date))
            throw new InvalidDataException("Full-date calendar exception changed.");
        var sample = new SharpSample();
        string[] same = ["year-agree", "agree", "agree", "missing", "missing", "missing", "missing", "different", "agree", "SameName"];
        string[] different = [.. same];
        different[0] = "partial-gap-2";
        for (int i = 0; i < 20000; i++)
        {
            sample.Add(0, i < 1000 ? different : same);
            sample.Add(1, i < 3000 ? same : different);
        }
        var fit = sample.Finish();
        var birth = fit.Independent[0];
        if (birth.Groups.Length != 2 || birth.Groups.Any(g => g.Same < 200 || g.Different < 200) ||
            LearnedDirection(["absent", "SameName"], Lookup(fit.Independent)) != (false, false) ||
            fit.Independent[3].Groups.Length != 0 || fit.Underlying.Length != 8 || fit.Underlying[0].Raw.Values.Sum(n => n[0]) != 20000 ||
            Underlying(same, Lookup(fit.Independent))[0] != "birth/year-agree")
            throw new InvalidDataException("Sharp rate support or dependence handling changed.");

        ScoreCalibration.SelfCheck();
        var corrected = new SharpSample(true);
        for (int i = 0; i < 20000; i++)
        {
            // Intentionally reverse the gender levels, retain rare document agreement.
            corrected.Add(0, [i < 100 ? "partial-gap-2" : "day-agree", i < 1000 ? "agree" : "different", "missing",
                i < 100 ? "agree" : "different", "missing", "missing", "missing", i < 10000 ? "agree" : "different", "missing", "SameName"]);
            corrected.Add(1, [i < 18000 ? "partial-gap-2" : "day-agree", i < 18000 ? "agree" : "different", "missing",
                i < 1 ? "agree" : "different", "missing", "missing", "missing", i < 10000 ? "agree" : "different", "missing", "SameName"]);
        }
        var fixedRates = corrected.Finish();
        var learned = Lookup(fixedRates.Independent);
        var allLevels = fixedRates.Independent.SelectMany(f => f.Groups).ToArray();
        if (learned[1].Values.Any(r => r != 1) || learned[7].Values.Any(r => r != 1) ||
            learned[3]["agree"] <= 1 || learned[0]["partial-gap-2"] >= 1 || allLevels.Any(g => g.Levels.Length != 1 ||
            g.Ratio != 1 && Math.Sign(g.Ratio - 1) != SharpSign(g.Levels[0])))
            throw new InvalidDataException("Corrected level intervals or direction changed.");
        string[] allAgree = ["day-agree", "agree", "agree", "agree", "agree", "title-agree", "missing", "agree", "agree", "SameName"];
        var guard = CorrectedFactors(allAgree, StrictGrade.SameName, learned);
        var p = SubsetProbabilities([guard.Name], [guard.RetainedProduct], [1, 1e-14])[0];
        if (p >= .01 || guard.Lower || guard.RetainedProduct < 1 ||
            CorrectedFactors(["partial-gap-2", "agree", "missing", "missing", "missing", "missing", "missing", "different", "missing", "SameName"],
                StrictGrade.SameName, learned).Lower)
            throw new InvalidDataException("Agreeing evidence or duplicate birth/role evidence entered the NO_MATCH tail.");

    }

    private static Dictionary<string, double>[] Lookup(RateField[] fields) => fields.Select(f =>
        f.Groups.SelectMany(g => g.Levels.Select(l => (Level: l, g.Ratio))).ToDictionary(p => p.Level, p => p.Ratio)).ToArray();

    private static string[] Underlying(string[] fields, Dictionary<string, double>[] ratios)
    {
        string Stronger(int primary, int contextual)
        {
            int selected = StrongerIndex(primary, contextual, fields, ratios);
            return fields[selected] == "missing" ? "missing" : BankFields[selected] + "/" + fields[selected];
        }
        return [Stronger(0, 7), Stronger(1, 8), .. fields[2..7], fields[9]];
    }

    private static int StrongerIndex(int primary, int contextual, string[] fields, Dictionary<string, double>[] ratios)
    {
        double Strength(int i) => Math.Abs(Math.Log(ratios[i].GetValueOrDefault(fields[i], 1)));
        return fields[primary] == "missing" || (fields[contextual] != "missing" && Strength(contextual) > Strength(primary)) ? contextual : primary;
    }

    private static (bool Lower, bool Upper) LearnedDirection(string[] levels, Dictionary<string, double>[] ratios)
    {
        var evidence = levels.Take(levels.Length - 1).Select((v, i) => ratios[i].GetValueOrDefault(v, 1)).ToArray();
        return (evidence.Any(v => v < 1), evidence.Any(v => v > 1));
    }

    // A same reading in the same script means distinct written names. "None"
    // can also denote an unreadable name. An ambiguous partial has no sign.
    private static int SharpSign(string level)
    {
        if (level == "calendar-gap-11") return 0;
        if (level is "agree" or "SameName" || level.EndsWith("-agree", StringComparison.Ordinal)) return 1;
        if (Difference(level) || level is "NativeConflict" or "OneError" or "ShortTwoErrors" or "TwoErrors" or "SameReading") return -1;
        return 0;
    }

    private sealed record SharpPrediction(Prediction Prediction, bool[] Lower, Prediction Independent,
        double[] Priors, string[][] Retained, (bool Lower, bool Upper)[] Directions);

    private static Func<BankTrial, BankFit, double, SharpPrediction> PrepareCorrectedSharp(SharpRates rates)
    {
        if (!rates.Corrected) throw new InvalidDataException("Corrected level rates are required.");
        var ratios = Lookup(rates.Independent);
        return (trial, fit, share) =>
        {
            var rows = trial.Case.Rows;
            var mass = BankMass(trial, fit, share);
            var names = new double[rows.Length];
            var multi = new double[rows.Length];
            var one = new double[rows.Length];
            var retained = new string[rows.Length][];
            var directions = new (bool Lower, bool Upper)[rows.Length];
            var lower = new bool[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                string[] raw = [.. row.Fields, ScoreNameLevel(row)];
                var factors = CorrectedFactors(raw, row.Row.Route.Strict, ratios);
                names[i] = factors.Name;
                multi[i] = factors.Independent;
                one[i] = factors.RetainedProduct;
                retained[i] = factors.Retained;
                lower[i] = factors.Lower;
                directions[i] = (factors.Lower, factors.Upper);
            }
            var units = Enumerable.Repeat(1d, rows.Length).ToArray();
            return new(new(trial.Case, SubsetProbabilities(names, one, mass)), lower,
                new(trial.Case, SubsetProbabilities(names, multi, mass)), SubsetProbabilities(units, units, mass), retained, directions);
        };
    }

    private static (double Name, double Independent, double RetainedProduct, string[] Retained, bool Lower, bool Upper)
        CorrectedFactors(string[] raw, StrictGrade strict, Dictionary<string, double>[] ratios)
    {
        double R(int i) => ratios[i].GetValueOrDefault(raw[i], 1);
        int[] retained = [StrongerIndex(0, 7, raw, ratios), StrongerIndex(1, 8, raw, ratios), 2, 3, 4, 5, 6];
        double name = R(raw.Length - 1);
        bool informativeNegative = name < 1 || retained.Any(i => R(i) < 1);
        int nameDisagreement = SharpSign(raw[^1]) < 0 ? 1 : 0;
        int conflicts = retained.Count(i => SharpSign(raw[i]) < 0) + nameDisagreement;
        bool lower = informativeNegative && conflicts >= 2 && retained.Any(i => raw[i] != "missing");
        var visible = retained.Select(i => raw[i]).ToList();
        // The 091 table counts non-exact strict names separately. A native
        // conflict can occur even where the romanised strict grade is SameName.
        if (nameDisagreement == 1 && strict is StrictGrade.None or StrictGrade.SameName) visible.Add("different");
        return (name, Enumerable.Range(0, BankFields.Length).Aggregate(1d, (v, i) => v * R(i)),
            retained.Aggregate(1d, (v, i) => v * R(i)), [.. visible], lower, retained.Any(i => R(i) > 1));
    }

    private static object SharpTables(List<BankTrial> cases, BankFit fit, double prior, Dictionary<string, double>? settings, SharpRates rates, bool audit)
    {
        if (rates.Corrected)
        {
            var score = PrepareCorrectedSharp(rates);
            var all = cases.Select(t => score(t, fit, settings?.GetValueOrDefault(t.List, prior) ?? prior)).ToArray();
            return BankTables(cases, all.Select(p => p.Prediction).ToArray(), all.Select(p => p.Priors).ToArray(),
                all.Select(p => p.Independent).ToArray(), all.Select(p => p.Retained).ToArray(), all.Select(p => p.Directions).ToArray(), audit, pooledCalibration: true);
        }
        var independent = Lookup(rates.Independent);
        var underlying = Lookup(rates.Underlying);
        var both = new Prediction[cases.Count];
        var single = new Prediction[cases.Count];
        var priors = new double[cases.Count][];
        var retained = new string[cases.Count][][];
        var directions = new (bool Lower, bool Upper)[cases.Count][];
        for (int t = 0; t < cases.Count; t++)
        {
            var trial = cases[t];
            var rows = trial.Case.Rows;
            var mass = BankMass(trial, fit, settings?.GetValueOrDefault(trial.List, prior) ?? prior);
            var names = new double[rows.Length];
            var multi = new double[rows.Length];
            var one = new double[rows.Length];
            retained[t] = new string[rows.Length][];
            directions[t] = new (bool Lower, bool Upper)[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                string[] raw = [.. rows[i].Fields, rows[i].Row.Route.Strict.ToString()];
                var grouped = Underlying(raw, independent);
                retained[t][i] = grouped[..^1].Select(v => v[(v.IndexOf('/') + 1)..]).ToArray();
                directions[t][i] = LearnedDirection(grouped, underlying);
                names[i] = independent[^1].GetValueOrDefault(raw[^1], 1);
                double Product(string[] levels, Dictionary<string, double>[] lr) =>
                    levels.Take(levels.Length - 1).Select((level, f) => lr[f].GetValueOrDefault(level, 1)).Aggregate(1d, (x, y) => x * y);
                multi[i] = Product(raw, independent);
                one[i] = Product(grouped, underlying);
            }
            var units = Enumerable.Repeat(1d, rows.Length).ToArray();
            priors[t] = SubsetProbabilities(units, units, mass);
            both[t] = new(trial.Case, SubsetProbabilities(names, multi, mass));
            single[t] = new(trial.Case, SubsetProbabilities(names, one, mass));
        }
        return BankTables(cases, single, priors, both, retained, directions, audit);
    }
}
