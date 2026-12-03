using System.Text.Json;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly double[] LowerCuts = [.01, .001, .0001];
    private static readonly double[] UpperCuts = [.1, .01];
    private sealed record Rates(int Same, int Different);
    private sealed record AttachmentFit(Dictionary<string, double[]> Multiplicity, Dictionary<string, Rates> NameSelection, Dictionary<string, Rates>[] Counts);
    private sealed record Reliability(int Count, int Same, double? Predicted, double? Observed, double? Low, double? High, bool Supported);
    private sealed record Prediction(AttachedCase Case, double[] Probabilities);

    private static string PriorGroup(AttachedCase c) => c.Rows.Any(r => r.Row.Route.Strict == StrictGrade.SameName) ? "same-name" : "other-name";
    private static AttachmentFit Train(IEnumerable<AttachedCase> training, int fieldCount = 7)
    {
        var cases = training.ToArray();
        var counts = Enumerable.Range(0, fieldCount).Select(_ => new Dictionary<string, Rates>()).ToArray();
        var known = cases.Where(c => c.Rows.All(r => r.Row.Score.Truth < 2)).ToArray();
        int max = Math.Max(1, known.Select(c => c.Rows.Count(r => r.Row.Score.Truth == 0)).DefaultIfEmpty().Max());
        var multiplicity = new Dictionary<string, double[]>();
        foreach (string group in new[] { "same-name", "other-name" })
        {
            var mass = Enumerable.Repeat(.5, max + 1).ToArray();
            foreach (var c in known.Where(c => PriorGroup(c) == group)) mass[c.Rows.Count(r => r.Row.Score.Truth == 0)]++;
            multiplicity[group] = mass;
        }
        var names = new Dictionary<string, Rates>();
        foreach (var r in cases.SelectMany(c => c.Rows).Where(r => r.Row.Score.Truth < 2))
        {
            string key = r.Row.Route.Strict.ToString();
            var n = names.GetValueOrDefault(key) ?? new(0, 0);
            names[key] = r.Row.Score.Truth == 0 ? n with { Same = n.Same + 1 } : n with { Different = n.Different + 1 };
        }
        foreach (var c in cases)
            foreach (var r in c.Rows.Where(r => r.Row.Score.Truth < 2))
                for (int f = 0; f < counts.Length; f++)
                {
                    string level = r.Fields[f];
                    if (level == "missing") continue;
                    var n = counts[f].GetValueOrDefault(level) ?? new(0, 0);
                    counts[f][level] = r.Row.Score.Truth == 0 ? n with { Same = n.Same + 1 } : n with { Different = n.Different + 1 };
                }
        return new(multiplicity, names, counts);
    }

    private static Dictionary<string, double>[] Ratios(AttachmentFit fit) => fit.Counts.Select(counts =>
    {
        double same = counts.Values.Sum(x => x.Same) + .5 * counts.Count;
        double other = counts.Values.Sum(x => x.Different) + .5 * counts.Count;
        return counts.ToDictionary(x => x.Key, x => (x.Value.Same + .5) / same / ((x.Value.Different + .5) / other));
    }).ToArray();

    private static Prediction Predict(AttachedCase c, AttachmentFit fit, Dictionary<string, double>[] ratios)
    {
        var selection = new double[c.Rows.Length];
        var evidence = new double[c.Rows.Length];
        for (int i = 0; i < c.Rows.Length; i++)
        {
            var r = c.Rows[i];
            var name = fit.NameSelection.GetValueOrDefault(r.Row.Route.Strict.ToString()) ?? new(0, 0);
            selection[i] = (name.Same + .5) / (name.Different + .5);
            evidence[i] = 1;
            for (int f = 0; f < r.Fields.Length; f++) evidence[i] *= ratios[f].GetValueOrDefault(r.Fields[f], 1);
        }
        return new(c, SubsetProbabilities(selection, evidence, fit.Multiplicity[PriorGroup(c)]));
    }

    // H is a subset of the supplied Profiles. Two list records can both refer to this customer.
    private static double[] SubsetProbabilities(double[] selection, double[] evidence, double[] mass)
    {
        int n = selection.Length, degree = Math.Min(n, mass.Length - 1);
        var priorCoefficients = new double[degree + 1];
        priorCoefficients[0] = 1;
        var prefix = new double[n + 1, degree + 1];
        prefix[0, 0] = 1;
        for (int i = 0; i < n; i++)
        {
            double weight = selection[i] * evidence[i];
            prefix[i + 1, 0] = 1;
            for (int k = degree; k >= 1; k--)
            {
                priorCoefficients[k] += selection[i] * priorCoefficients[k - 1];
                prefix[i + 1, k] = prefix[i, k] + weight * prefix[i, k - 1];
            }
        }
        var scales = priorCoefficients.Select((a, k) => mass[k] / a).ToArray();
        double total = scales.Select((scale, k) => scale * prefix[n, k]).Sum();
        var probabilities = new double[n];
        var suffix = new double[degree + 1];
        suffix[0] = 1;
        for (int i = n - 1; i >= 0; i--)
        {
            for (int k = 1; k <= degree; k++)
                for (int j = 0; j < k; j++)
                    probabilities[i] += scales[k] * (selection[i] * evidence[i]) * prefix[i, j] * suffix[k - j - 1] / total;
            probabilities[i] = Math.Clamp(probabilities[i], 0, 1);
            for (int k = degree; k >= 1; k--) suffix[k] += (selection[i] * evidence[i]) * suffix[k - 1];
        }
        return probabilities;
    }

    private static Reliability Interval(IEnumerable<(double Probability, bool Same)> pairs)
    {
        int n = 0, same = 0;
        double sum = 0;
        foreach (var pair in pairs) { n++; if (pair.Same) same++; sum += pair.Probability; }
        if (n == 0) return new(0, 0, null, null, null, null, false);
        const double z = 1.959963984540054;
        double observed = (double)same / n, predicted = sum / n, scale = 1 + z * z / n;
        double center = (observed + z * z / (2 * n)) / scale;
        double half = z / scale * Math.Sqrt(observed * (1 - observed) / n + z * z / (4d * n * n));
        return new(n, same, predicted, observed, Math.Max(0, center - half), Math.Min(1, center + half),
            n >= 30 && Math.Abs(predicted - center) <= half + 1e-14);
    }

    private static (double Probability, bool Same)[] Labelled(IEnumerable<Prediction> data, bool before, bool legacy)
        => data.SelectMany(c => c.Case.Rows.Select((r, i) => (r, i))
            .Where(x => x.r.Row.Score.Truth < 2 && (legacy ? x.r.Row.Score.Direct : x.r.Narrow) == "REVIEW")
            .Select(x => (before ? x.r.Row.Score.Posterior : c.Probabilities[x.i], x.r.Row.Score.Truth == 0))).ToArray();

    private static Reliability[] Bins((double Probability, bool Same)[] pairs) => Enumerable.Range(0, 10)
        .Select(i => Interval(pairs.Where(p => Math.Min(9, (int)(p.Probability * 10)) == i))).ToArray();

    private static string Key(double value) => value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    private static Dictionary<string, Reliability> Tails(IEnumerable<Prediction> data)
    {
        var tails = new Dictionary<string, Reliability>();
        var pairs = Labelled(data, false, false);
        foreach (double cut in LowerCuts) tails["lower/" + Key(cut)] = Interval(pairs.Where(p => p.Probability < cut));
        foreach (double cut in UpperCuts)
        {
            var eligible = data.SelectMany(c => c.Case.Rows.Select((r, i) => (r, p: c.Probabilities[i])))
                .Where(x => x.r.Narrow == "REVIEW" && x.r.Row.Score.Truth < 2 && Guard(x.r) && (1 - x.p) / x.p < cut)
                .Select(x => (x.p, x.r.Row.Score.Truth == 0));
            tails["upper/" + Key(cut)] = Interval(eligible);
        }
        return tails;
    }

    private static bool Guard(Candidate r) => r.Row.Route.Strict == StrictGrade.SameName;

    private static object MeasureAnswers(List<AttachedCase> cases, JsonElement? frozen, bool world, bool audit = false)
    {
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var fits = frozen?.GetProperty("results").GetProperty("fits").Deserialize<AttachmentFit[]>(json)
            ?? [Train(cases.Where((_, i) => i % 2 == 1)), Train(cases.Where((_, i) => i % 2 == 0))];
        var ratios = fits.Select(Ratios).ToArray();
        var predictions = cases.Select((c, i) => Predict(c, fits[i % 2], ratios[i % 2])).ToArray();
        var frozenTails = frozen?.GetProperty("results").GetProperty("validationTails").Deserialize<Dictionary<string, Reliability>>(json)
            ?? Tails(predictions);
        var frozenBins = frozen?.GetProperty("results").GetProperty("validationBins").Deserialize<Reliability[]>(json)
            ?? Bins(Labelled(predictions, false, false));
        var observed = Labelled(predictions, false, false);
        var calibration = Bins(observed);
        var localTails = Tails(predictions);
        bool calibrated = world && calibration.Any(b => b.Count > 0) && calibration.Where(b => b.Count > 0).All(b => b.Supported);
        var highDifferent = cases.SelectMany(c => c.Rows.Where(r => r.Row.Score.Direct == "REVIEW" && r.Row.Score.Truth == 1 && r.Row.Score.Posterior > .9)
            .Select(_ => c.Kind)).CountBy(x => x).ToDictionary();
        return new
        {
            fits,
            validationTails = frozenTails,
            validationBins = frozenBins,
            observedTails = localTails,
            before = Bins(Labelled(predictions, true, true)),
            after = Bins(Labelled(predictions, false, true)),
            narrowCalibration = calibration,
            allOccupiedBinsSupported = calibrated,
            highDifferent,
            measurement = AssessArms(predictions, frozenTails, frozenBins, localTails, calibrated, world, calibration, audit)
        };
    }
}
