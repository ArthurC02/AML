using System.Text.Json;

namespace Aml.MatchEval;

internal sealed class LayerFormula
{
    internal static readonly string[] Names = ["A", "B", "C", "D", "E", "B-flat", "B-independent", "B-veto", "B-missing"];
    private readonly JsonElement options;
    private readonly string[][] levels;
    private readonly double[][] m, u;
    private readonly double[] neighbours;
    private readonly double neighbourCount;
    private readonly double population, referenceName, dependence, maxFuzzy, floor, missingBits, veto, pointNeutral, pointsPerBit;
    private readonly Dictionary<string, int>[] indices;
    private readonly int[] offsets;
    private double prior, residualPrior, intercept;
    private double[][] emM, emU;
    private double[] beta;
    private int priorIterations, emIterations, logisticIterations;

    internal LayerFormula(JsonElement cfg)
    {
        options = cfg.GetProperty("formula");
        double Number(string name) => options.GetProperty(name).GetDouble();
        population = Number("population");
        referenceName = Number("referenceNameFrequency");
        dependence = Number("dependence");
        maxFuzzy = Number("maxFuzzyShare");
        floor = Number("probFloor");
        missingBits = Number("missingBits");
        veto = Number("vetoScore");
        pointNeutral = Number("pointNeutral");
        pointsPerBit = Number("pointsPerBit");
        prior = Number("priorStart");
        var fields = options.GetProperty("fieldOrder").EnumerateArray().Select(field =>
            options.GetProperty("fields").GetProperty(field.GetString()!).EnumerateObject().ToArray()).ToArray();
        levels = fields.Select(field => field.Select(p => p.Name).ToArray()).ToArray();
        indices = levels.Select(field => field.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i)).ToArray();
        m = fields.Select(field => field.Select(p => p.Value[0].GetDouble()).ToArray()).ToArray();
        u = fields.Select(field => field.Select(p => p.Value[1].GetDouble()).ToArray()).ToArray();
        neighbours = levels[0].Select(name => options.GetProperty("neighbours").TryGetProperty(name, out var n) ? n.GetDouble() : 0).ToArray();
        neighbourCount = neighbours.Sum();
        var span = Number("birthSpanYears");
        u[1][indices[1]["agree"]] = 1 / (Number("daysPerYear") * span);
        u[1][indices[1]["month"]] = 1 / (Number("monthsPerYear") * span);
        u[1][indices[1]["year"]] = 1 / span;
        u[1][indices[1]["partial"]] = (2 * cfg.GetProperty("birthToleranceYears").GetInt32() + 1) / span;
        u[1][indices[1]["conflict"]] = 1 - u[1].Where((_, i) => levels[1][i] != "conflict").Sum();
        if (m.Concat(u).Any(field => field.Any(value => value <= 0 || value >= 1)
            || Math.Abs(field.Sum() - 1) > 1e-8)) throw new InvalidDataException("Invalid layer-formula level probabilities.");
        emM = Clone(m);
        emU = Clone(u);
        offsets = new int[fields.Length];
        for (int f = 1; f < fields.Length; f++) offsets[f] = offsets[f - 1] + levels[f - 1].Length;
        beta = new double[levels.Sum(field => field.Length)];
    }

    private static double[][] Clone(double[][] fields) => fields.Select(field => (double[])field.Clone()).ToArray();
    private double Clip(double value) => Math.Clamp(value, floor, 1 - floor);
    private static double LogOdds(double p) => Math.Log(p) - double.LogP1(-p);
    private static double Logistic(double x) => x < 0 ? Math.Exp(x) / (1 + Math.Exp(x)) : 1 / (1 + Math.Exp(-x));
    private double Frequency(double value, double fallback) => Clip(value > 0 ? value : fallback);

    private int Encode(string[] input, Span<int> ids)
    {
        if (input.Length != levels.Length) throw new InvalidDataException("Unexpected layer field count.");
        int code = 0;
        for (int f = 0; f < levels.Length; f++)
        {
            ids[f] = input[f] == "missing" ? -1 : indices[f][input[f]];
            code = checked(code * (levels[f].Length + 1) + ids[f] + 1);
        }
        return code;
    }

    private double NameChance(int level, double customer, double profile, bool flat, bool independent)
    {
        var divisor = independent ? dependence : 1;
        double exact = flat ? referenceName : Frequency(customer, referenceName) / divisor;
        exact = Clip(exact);
        if (levels[0][level] == "exact") return exact;
        var common = flat ? exact : Math.Max(exact, Frequency(profile, referenceName) / divisor);
        var scale = Math.Min(common, (1 - exact) * maxFuzzy / neighbourCount);
        return Clip(neighbours[level] > 0 ? scale * neighbours[level] : 1 - exact - neighbourCount * scale);
    }

    // The exact category keeps its observed term frequency; remaining categories
    // share its complement in the proportions of the stated or EM-estimated table.
    private double Anchored(int f, int id, double exact, double[][] distribution)
    {
        int anchor = indices[f][f == 0 ? "exact" : "agree"];
        if (id == anchor) return exact;
        return Clip((1 - exact) * distribution[f][id] / (1 - distribution[f][anchor]));
    }

    private double Chance(int f, int id, double customer, double profile, double nation, string formula)
    {
        if (f == 0)
            return formula == "C" ? Anchored(f, id, Frequency(customer, referenceName), emU)
                : NameChance(id, customer, profile, formula == "B-flat", formula == "B-independent");
        var distribution = formula == "C" ? emU : u;
        return f == 3 ? Anchored(f, id, Frequency(nation, u[f][indices[f]["agree"]]), distribution) : distribution[f][id];
    }

    internal (double M, double U, bool Conflict) StatedField(int field, LayerObservation row)
    {
        string level = row.Levels[field];
        if (level == "missing") return (1, 1, false);
        int id = indices[field][level];
        return (m[field][id], Chance(field, id, row.NameFrequency, row.OtherNameFrequency, row.NationalityFrequency, "B"), IsConflict(level));
    }

    private static bool IsConflict(string level) => level is "conflict" or "unrelated";

    internal static bool Veto(LayerObservation row) => Array.Exists(row.Levels, IsConflict);

    private double Evidence(string formula, ReadOnlySpan<int> ids, double customer, double profile, double nation)
    {
        double bits = formula == "D" ? -Math.Log2(population) : 0;
        for (int f = 0; f < ids.Length; f++)
        {
            int id = ids[f];
            if (id < 0)
            {
                if (formula == "B-missing") bits += missingBits;
                continue;
            }
            bool conflict = IsConflict(levels[f][id]);
            if (formula == "B-veto" && conflict) return veto;
            var chance = Chance(f, id, customer, profile, nation, formula);
            var match = formula == "C" ? emM[f][id] : m[f][id];
            bits += formula == "D" ? (conflict ? Math.Log2(match) : -Math.Log2(chance)) : Math.Log2(match / chance);
        }
        return bits;
    }

    private double Linear(ReadOnlySpan<int> ids)
    {
        var logit = intercept;
        for (int f = 0; f < ids.Length; f++)
            if (ids[f] >= 0) logit += beta[offsets[f] + ids[f]];
        return logit;
    }

    internal (double Score, double Probability) Score(string name, LayerObservation row)
    {
        if (name == "A")
        {
            var points = (double)row.Points;
            return (points, Logistic(LogOdds(prior) + (points - pointNeutral) / pointsPerBit * Math.Log(2)));
        }
        Span<int> ids = stackalloc int[levels.Length];
        Encode(row.Levels, ids);
        if (name == "E")
        {
            double logit = Linear(ids);
            return (logit, Logistic(logit));
        }
        if (name is not ("B" or "C" or "D" or "B-flat" or "B-independent" or "B-veto" or "B-missing"))
            throw new ArgumentException("Unknown layer formula.", nameof(name));
        var bits = Evidence(name, ids, row.NameFrequency, row.OtherNameFrequency, row.NationalityFrequency);
        return (name == "D" ? bits * Math.Log10(2) : bits, Logistic(LogOdds(prior) + bits * Math.Log(2)));
    }

    private sealed record Pattern(int[] Ids, double Name, double Nation)
    {
        internal int Count;
    }

    private sealed record Labelled(int[] Ids)
    {
        internal int Count, Same;
    }

    internal static LayerFormula Fit(IReadOnlyList<LayerObservation> rows, JsonElement cfg,
        IReadOnlyList<LayerObservation>? postL2 = null)
    {
        var model = new LayerFormula(cfg);
        model.EstimatePrior(postL2 ?? rows);
        model.EstimateEm(rows);
        model.FitLogistic(rows);
        return model;
    }

    private void EstimatePrior(IReadOnlyList<LayerObservation> rows)
    {
        if (rows.Count == 0) return;
        var likelihoods = new SortedDictionary<double, int>();
        Span<int> ids = stackalloc int[levels.Length];
        foreach (var row in rows)
        {
            Encode(row.Levels, ids);
            var logRatio = Evidence("B", ids, row.NameFrequency, row.OtherNameFrequency, row.NationalityFrequency) * Math.Log(2);
            likelihoods[logRatio] = likelihoods.GetValueOrDefault(logRatio) + 1;
        }
        var limit = options.GetProperty("emIterations").GetInt32();
        for (int i = 0; i < limit; i++)
        {
            var previous = prior;
            double offset = LogOdds(prior);
            prior = Clip(likelihoods.Sum(p => p.Value * Logistic(offset + p.Key)) / rows.Count);
            priorIterations++;
            if (Math.Abs(prior - previous) < options.GetProperty("emTolerance").GetDouble()) break;
        }
    }

    private void EstimateEm(IReadOnlyList<LayerObservation> rows)
    {
        residualPrior = prior;
        if (rows.Count == 0) return;
        var grouped = new Dictionary<(int Code, double Name, double Nation), Pattern>();
        Span<int> ids = stackalloc int[levels.Length];
        foreach (var row in rows)
        {
            var key = (Encode(row.Levels, ids), row.NameFrequency, row.NationalityFrequency);
            if (!grouped.TryGetValue(key, out var pattern))
                grouped.Add(key, pattern = new(ids.ToArray(), row.NameFrequency, row.NationalityFrequency));
            pattern.Count++;
        }
        var patterns = grouped.OrderBy(p => p.Key).Select(p => p.Value).ToArray();
        double pseudo = options.GetProperty("emPseudoCount").GetDouble();
        for (int i = 0; i < options.GetProperty("emIterations").GetInt32(); i++)
        {
            var a = m.Select(field => field.Select(p => p * pseudo).ToArray()).ToArray();
            var b = u.Select(field => field.Select(p => p * pseudo).ToArray()).ToArray();
            var share = LogOdds(residualPrior);
            double sum = 0;
            foreach (var p in patterns)
            {
                double weight = p.Count * Logistic(share + Evidence("C", p.Ids, p.Name, p.Name, p.Nation) * Math.Log(2));
                sum += weight;
                for (int f = 0; f < levels.Length; f++)
                {
                    int id = p.Ids[f];
                    if (id < 0) continue;
                    a[f][id] += weight;
                    b[f][id] += p.Count - weight;
                }
            }
            var next = Clip(sum / rows.Count);
            var change = Math.Abs(next - residualPrior);
            residualPrior = next;
            for (int f = 0; f < levels.Length; f++)
            {
                var aSum = a[f].Sum();
                var bSum = b[f].Sum();
                for (int j = 0; j < levels[f].Length; j++)
                {
                    double newM = a[f][j] / aSum, newU = b[f][j] / bSum;
                    change = Math.Max(change, Math.Max(Math.Abs(emM[f][j] - newM), Math.Abs(emU[f][j] - newU)));
                    emM[f][j] = newM;
                    emU[f][j] = newU;
                }
            }
            emIterations++;
            if (change < options.GetProperty("emTolerance").GetDouble()) break;
        }
    }

    private void FitLogistic(IReadOnlyList<LayerObservation> rows)
    {
        // E alone reads truth. An undecidable pair supplies no class label.
        var labelled = new SortedDictionary<int, Labelled>();
        Span<int> ids = stackalloc int[levels.Length];
        foreach (var row in rows)
        {
            if (row.Truth is not bool same) continue;
            int key = Encode(row.Levels, ids);
            if (!labelled.TryGetValue(key, out var pattern)) labelled.Add(key, pattern = new(ids.ToArray()));
            pattern.Count++;
            if (same) pattern.Same++;
        }
        var total = labelled.Values.Sum(x => x.Count);
        intercept = LogOdds(total == 0 ? prior : Clip((double)labelled.Values.Sum(x => x.Same) / total));
        if (total == 0) return;
        double step = options.GetProperty("logisticStep").GetDouble(), l2 = options.GetProperty("logisticL2").GetDouble();
        for (int i = 0; i < options.GetProperty("logisticIterations").GetInt32(); i++)
        {
            var gradient = new double[beta.Length];
            double residual = 0;
            foreach (var p in labelled.Values)
            {
                double error = p.Same - p.Count * Logistic(Linear(p.Ids));
                residual += error;
                for (int f = 0; f < levels.Length; f++)
                    if (p.Ids[f] >= 0) gradient[offsets[f] + p.Ids[f]] += error;
            }
            double adjustment = step * residual / total;
            intercept += adjustment;
            double change = Math.Abs(adjustment);
            for (int j = 0; j < beta.Length; j++)
            {
                adjustment = step * (gradient[j] / total - l2 * beta[j]);
                beta[j] += adjustment;
                change = Math.Max(change, Math.Abs(adjustment));
            }
            logisticIterations++;
            if (change < options.GetProperty("logisticTolerance").GetDouble()) break;
        }
    }

    internal object Freeze() => new { prior, residualPrior, emM, emU, intercept, beta, priorIterations, emIterations, logisticIterations };

    internal static LayerFormula Restore(JsonElement saved, JsonElement cfg) => new(cfg)
    {
        prior = saved.GetProperty("prior").GetDouble(),
        residualPrior = saved.GetProperty("residualPrior").GetDouble(),
        emM = saved.GetProperty("emM").Deserialize<double[][]>()!,
        emU = saved.GetProperty("emU").Deserialize<double[][]>()!,
        intercept = saved.GetProperty("intercept").GetDouble(),
        beta = saved.GetProperty("beta").Deserialize<double[]>()!,
        priorIterations = saved.GetProperty("priorIterations").GetInt32(),
        emIterations = saved.GetProperty("emIterations").GetInt32(),
        logisticIterations = saved.GetProperty("logisticIterations").GetInt32()
    };
}
