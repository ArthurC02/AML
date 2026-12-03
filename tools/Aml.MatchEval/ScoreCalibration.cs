using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Aml.MatchEval;

internal static class ScoreCalibration
{
    private static readonly string[] Settings = ["parameterSha256", "caseWorld", "dependence", "requestedProfiles", "cases", "tableSha256"];

    // Use the smaller tail and sum decreasing terms. The identity
    // P(X>=k) = 1 - P(n-X>=n-k+1) avoids summing across the mode.
    internal static double Tail(int n, int k, double p)
    {
        if (n < 0 || k < 0 || k > n || !(p >= 0 && p <= 1)) throw new ArgumentOutOfRangeException(nameof(k));
        if (k == 0 || p == 1) return 1;
        if (p == 0) return 0;
        if (k <= n * p) return Math.Clamp(1 - Tail(n, n - k + 1, 1 - p), 0, 1);
        double log = LogFactorial(n) - LogFactorial(k) - LogFactorial(n - k)
            + k * Math.Log(p) + (n - k) * double.LogP1(-p);
        double odds = p / (1 - p), sum = 1, term = 1;
        for (int j = k; j < n; j++)
        {
            term *= (n - j) * odds / (j + 1);
            sum += term;
            if (term <= 1e-16 * sum) break;
        }
        return Math.Clamp(Math.Exp(log) * sum, 0, 1);
    }

    private static double LogFactorial(int n)
    {
        if (n < 2) return 0;
        if (n < 32) return Enumerable.Range(2, n - 1).Sum(i => Math.Log(i));
        double inv = 1d / n;
        return (n + .5) * Math.Log(n) - n + .5 * Math.Log(2 * Math.PI) +
            inv * (1d / 12 - inv * inv * (1d / 360 - inv * inv / 1260));
    }

    // Two 97.5% equal-tailed exact marginal intervals give simultaneous coverage
    // of at least 95% by Bonferroni. Divide opposite endpoints for the rate ratio.
    internal static (double Low, double? High) RatioLimits(int same, int totalSame, int different, int totalDifferent)
    {
        static double Lower(int k, int n)
        {
            if (k == 0) return 0;
            double low = 0, high = 1;
            for (int i = 0; i < 52; i++)
            {
                double mid = (low + high) / 2;
                if (Tail(n, k, mid) < .0125) low = mid;
                else high = mid;
            }
            return low;
        }
        if (totalSame == 0 || totalDifferent == 0) return (0, null);
        double d = Lower(different, totalDifferent);
        return (Lower(same, totalSame) / (1 - Lower(totalDifferent - different, totalDifferent)),
            d == 0 ? null : (1 - Lower(totalSame - same, totalSame)) / d);
    }

    private sealed class Bin
    {
        internal int Count, Same;
        internal double Expected;
        internal double? PValue(bool lower)
        {
            if (Count == 0) return null;
            double p = Math.Clamp(Expected / Count, 0, 1);
            return lower ? Tail(Count, Same, p) : Tail(Count, Count - Same, 1 - p);
        }

        internal object Report(double from, double to, bool lower)
        {
            double? predicted = Count == 0 ? null : Expected / Count;
            double? observed = Count == 0 ? null : (double)Same / Count;
            double? p = PValue(lower);
            return new { from, to, Count, Same, Expected, predicted, observed, pOneSided = p, empty = Count == 0, fails = p.HasValue ? p < .05 : (bool?)null };
        }
    }

    internal static object PoolFiles(IReadOnlyList<string> jsonPaths)
    {
        if (jsonPaths.Count < 6) throw new ArgumentException("Calibration requires at least six distinct fresh seeds.");
        var seeds = new SortedSet<int>();
        var pools = new SortedDictionary<string, SortedDictionary<(double From, double To), Bin>>(StringComparer.Ordinal);
        string? reference = null;
        foreach (var path in jsonPaths.Order(StringComparer.Ordinal))
        {
            using var report = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = report.RootElement;
            int seed = root.GetProperty("seed").GetInt32();
            if (root.GetProperty("experiment").GetString() != "score-items" || root.GetProperty("mode").GetString() != "frozen" ||
                root.GetProperty("source").GetString() != "world" || root.GetProperty("density").GetString() != "population" ||
                seed == 20261202 || seed is >= 910001 and <= 910100 || !seeds.Add(seed))
                throw new InvalidDataException("Expected independent fresh population transfers of score-items.");
            var results = root.GetProperty("results");
            string signature = string.Join("/", Settings.Select(k => root.TryGetProperty(k, out var field) ? field.GetRawText() : "")) + "/" +
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(results.GetProperty("fit").GetRawText() + results.GetProperty("rates").GetRawText())));
            reference ??= signature;
            if (signature != reference) throw new InvalidDataException("Pooled fresh runs use different settings or fitted rates.");
            foreach (string share in new[] { "0.01", "0.05", "0.2" })
            {
                var scenario = results.GetProperty("scenarios").GetProperty(share + "/" + share);
                var cuts = scenario.GetProperty("probability").GetProperty("tables").GetProperty("calibration");
                foreach (var cut in cuts.EnumerateObject())
                {
                    var key = share + "/" + cut.Name;
                    if (!pools.TryGetValue(key, out var bins)) pools.Add(key, bins = []);
                    foreach (var bin in cut.Value.GetProperty("bins").EnumerateArray())
                    {
                        var bounds = (bin.GetProperty("from").GetDouble(), bin.GetProperty("to").GetDouble());
                        if (!bins.TryGetValue(bounds, out var value)) bins.Add(bounds, value = new());
                        int count = bin.GetProperty("count").GetInt32();
                        value.Count += count;
                        value.Same += bin.GetProperty("same").GetInt32();
                        if (count > 0) value.Expected += bin.GetProperty("predicted").GetDouble() * count;
                    }
                }
                if (!cuts.TryGetProperty("L0.01-U0/overall", out _)) throw new InvalidDataException("Missing overall 1% calibration bins.");
            }
        }
        static bool Lower(string key) => !key.Contains("/L0-U", StringComparison.Ordinal);
        return new
        {
            seeds,
            alpha = .05,
            cuts = pools.ToDictionary(p => p.Key, p =>
            {
                bool lower = Lower(p.Key);
                var tested = p.Value.Values.Where(b => b.Count > 0).ToArray();
                int failing = tested.Count(b => b.PValue(lower) < .05);
                return new
                {
                    direction = lower ? "lower" : "upper",
                    occupied = tested.Length,
                    empty = p.Value.Count - tested.Length,
                    failing,
                    supported = tested.Length == 0 ? (bool?)null : failing == 0
                };
            }),
            bins = pools.ToDictionary(p => p.Key, p => p.Value.Select(b => b.Value.Report(b.Key.From, b.Key.To, Lower(p.Key))).ToArray())
        };
    }

    internal static void SelfCheck()
    {
        var upper = new Bin { Count = 4, Same = 1, Expected = 2 };
        if (Math.Abs(upper.PValue(false)!.Value - 5d / 16) > 1e-12 || new Bin().PValue(false) is not null ||
            Math.Round(Tail(242, 2, .004158), 4) != .2665 || Math.Round(Tail(1024, 3, .00055), 4) != .0196 ||
            Math.Abs(Tail(4, 1, .5) - .9375) > 1e-12 || Tail(3, 0, 0) != 1 || Tail(3, 3, 0) != 0)
            throw new InvalidDataException("Exact one-sided binomial calibration changed.");
    }
}
