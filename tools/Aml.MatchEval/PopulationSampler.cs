using System.Globalization;
using System.Text.Json.Nodes;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.MatchEval;

internal static partial class PopulationWorld
{
    internal sealed partial class Sampler
    {
        private sealed record MarginalsInput(char[] Glyphs, Dictionary<string, double> FamilyHead,
            Dictionary<string, double> Male, Dictionary<string, double> Female);
        private sealed record Marginals(Marginal Family, Marginal Male, Marginal Female, int TailGiven);
        private sealed record FullMassData(Dictionary<string, double> Published, (string Name, bool Female, int End)[] Rows,
            double FullMass, double RemovedMass, double MaximumMass);

        private readonly Marginals marginals;
        private readonly FullMassData fullData;
        private readonly Dictionary<char, string> readings;
        private readonly Dictionary<string, string> wade;
        private readonly double femaleShare, hanShare;
        private readonly int population, surnameListed, maleListed, femaleListed;
        private readonly Dictionary<string, double> styleMass = new(StringComparer.Ordinal);

        internal Sampler(JsonObject table, int tailSurnames)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tailSurnames);
            var styles = table["nameStyles"]!.AsObject();
            hanShare = styles["han"]!.GetValue<double>() / styles.Sum(p => p.Value!.GetValue<double>());
            var profile = NameFrequencyProfiles.Taiwan;
            population = profile.Population;
            var rows = profile.Lines().Select(l => l.Split('\t')).ToArray();
            var familyHead = Counts(rows.Where(r => r[0] == "SURNAME"));
            var male = Counts(rows.Where(r => r[0] is "SINGLE" or "GIVEN" && r[1] == "M"));
            var female = Counts(rows.Where(r => r[0] is "SINGLE" or "GIVEN" && r[1] == "F"));
            surnameListed = (int)familyHead.Values.Sum();
            maleListed = (int)male.Values.Sum();
            femaleListed = (int)female.Values.Sum();
            int femaleN = (int)Math.Round(population * table["femaleChance"]!.GetValue<double>(), MidpointRounding.AwayFromZero);
            femaleShare = (double)femaleN / population;
            ApplyRankPermutation(table, familyHead);
            var glyphs = rows.Where(r => r[0] is "GIVEN" or "SINGLE" or "SURNAME" or "FULL").SelectMany(r => r[2]).Distinct().Order().ToArray();
            readings = glyphs.ToDictionary(c => c, c => Romanization.ReadingKeys(c.ToString()) is [var first, ..] ? first : c.ToString());
            wade = LoadWade();
            marginals = BuildMarginals(new(glyphs, familyHead, male, female), tailSurnames, population, femaleN);
            fullData = BuildFullMass(rows, marginals, population, femaleShare, hanShare);
        }

        private static void ApplyRankPermutation(JsonObject table, Dictionary<string, double> familyHead)
        {
            var original = WorldComposition.Load(null)["surnameWeights"]!.AsObject();
            var changed = table["surnameWeights"]!.AsObject();
            string[] Rank(JsonObject weights) => original.Select(p => p.Key).Where(familyHead.ContainsKey)
                .OrderByDescending(k => weights[k]!.GetValue<double>()).ThenBy(k => k, StringComparer.Ordinal).ToArray();
            var holders = Rank(original).Select(k => familyHead[k]).ToArray();
            var shifted = Rank(changed);
            for (int i = 0; i < shifted.Length; i++) familyHead[shifted[i]] = holders[i];
        }

        private static Dictionary<string, string> LoadWade()
        {
            using var stream = typeof(Romanization).Assembly.GetManifestResourceStream("romanization.txt") ?? throw new InvalidDataException();
            using var reader = new StreamReader(stream);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            while (reader.ReadLine() is { } line)
                if (line.Length > 0 && line[0] != '#')
                {
                    var parts = line.Split('\t');
                    map.TryAdd(parts[0], parts[1].Split('/')[0]);
                }
            return map;
        }

        private static Marginals BuildMarginals(MarginalsInput input, int tailSurnames, int population, int femaleN)
        {
            var pairs = (from first in input.Glyphs from second in input.Glyphs select string.Concat(first, second)).ToArray();
            var tails = input.Glyphs.Select(c => c.ToString()).Concat(pairs).Where(n => !input.FamilyHead.ContainsKey(n)).Take(tailSurnames).ToArray();
            if (tails.Length != tailSurnames) throw new ArgumentException("Tail surname count exceeds the available synthetic combinations.");
            var givenTail = pairs.Where(n => !input.Male.ContainsKey(n) && !input.Female.ContainsKey(n)).ToArray();
            return new(Complete(input.FamilyHead, tails, population), Complete(input.Male, givenTail, population - femaleN, true),
                Complete(input.Female, givenTail, femaleN, true), givenTail.Length);
        }

        private static FullMassData BuildFullMass(string[][] rows, Marginals marginals, int population, double femaleShare, double hanShare)
        {
            var full = rows.Where(r => r[0] == "FULL").ToArray();
            var pub = Counts(full);
            int cumulative = 0;
            var fullList = full.Select(r => (r[2], r[1] == "F", cumulative += int.Parse(r[3], CultureInfo.InvariantCulture))).ToArray();
            double mass = (double)cumulative / population;
            double removed = pub.Keys.Sum(name => IndependentProbability(name, marginals, femaleShare));
            if (mass >= hanShare || removed >= 1 || fullList.Length == 0)
                throw new InvalidDataException("Invalid published full-name mass.");
            double maxMass = Math.Max(pub.Values.Max() / population, 2 * marginals.Family.Largest * Math.Max(marginals.Male.Largest, marginals.Female.Largest)
                * (hanShare - mass) / (1 - removed));
            return new(pub, fullList, mass, removed, maxMass);
        }

        private static Dictionary<string, double> Counts(IEnumerable<string[]> rows) => rows.GroupBy(r => r[2], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(r => double.Parse(r[3], CultureInfo.InvariantCulture)), StringComparer.Ordinal);

        private static Marginal Complete(Dictionary<string, double> counts, string[] tails, int size, bool twoCharacter = false)
        {
            double residual = size - counts.Values.Sum();
            if (residual <= 0 || tails.Length == 0) throw new InvalidDataException("No population mass for the unlisted names.");
            double top = twoCharacter ? counts.Where(kv => kv.Key.Length == 2).Min(kv => kv.Value) : counts.Values.Min();
            double minimum = top + tails.Length - 1, maximum = top * (tails.Length - 1) + 1;
            if (tails.Length < 2 || residual < minimum || residual > maximum)
                throw new InvalidDataException("Requested tail cannot contain residual mass with the stated endpoints.");
            if (residual == minimum || residual == maximum)
            {
                for (int i = 0; i < tails.Length; i++) counts.Add(tails[i], i == 0 || residual == maximum && i < tails.Length - 1 ? top : 1);
                return new(counts, size);
            }
            double exponent = FitExponent(tails.Length, top, residual);
            for (int i = 0; i < tails.Length; i++)
                counts.Add(tails[i], 1 + (top - 1) * Math.Pow(1d - (double)i / (tails.Length - 1), exponent));
            return new(counts, size);
        }

        private static double FitExponent(int length, double top, double residual)
        {
            double Total(double exponent) => Enumerable.Range(0, length).Sum(i => 1 + (top - 1) * Math.Pow(1d - (double)i / (length - 1), exponent));
            double lo = 0, hi = 1;
            while (Total(hi) > residual) hi *= 2;
            for (int k = 0; k < 44; k++)
            {
                double mid = (lo + hi) / 2;
                if (Total(mid) > residual) lo = mid; else hi = mid;
            }
            return hi;
        }

        internal WorldOrdinary.Name Draw(Random rng)
        {
            bool female;
            string surname, given;
            if (rng.NextDouble() < fullData.FullMass / hanShare)
            {
                int ticket = rng.Next(fullData.Rows[^1].End);
                var row = fullData.Rows.First(r => r.End > ticket);
                (female, surname, given) = (row.Female, row.Name[..1], row.Name[1..]);
            }
            else
            {
                do
                {
                    female = rng.NextDouble() < femaleShare;
                    surname = marginals.Family.Draw(rng.NextDouble());
                    given = (female ? marginals.Female : marginals.Male).Draw(rng.NextDouble());
                } while (fullData.Published.ContainsKey(surname + given));
            }
            var latin = string.Concat(surname.Select(c => readings[c])) + " " + string.Concat(given.Select(c => readings[c]));
            return new(surname + given, latin, surname, given, "Taiwan", female, Han: true);
        }

        internal (string Wade, string Pinyin) Romanisations(string familyName, string given)
        {
            string Wade(char c) => wade.GetValueOrDefault(readings[c], readings[c]);
            return (string.Concat(familyName.Select(Wade)) + " " + string.Join("-", given.Select(Wade)),
                string.Concat(familyName.Select(c => readings[c])) + " " + string.Join(" ", given.Select(c => readings[c])));
        }

        internal void RememberStyle(string name, double probability) => styleMass[name] = probability;

        internal double MaximumMass => fullData.MaximumMass;

        internal double Probability(string name) => fullData.Published.TryGetValue(name, out var count) ? count / population :
            styleMass.GetValueOrDefault(name) + (hanShare - fullData.FullMass) * IndependentProbability(name, marginals, femaleShare) / (1 - fullData.RemovedMass);

        private static double IndependentProbability(string name, Marginals marginals, double femaleShare)
        {
            double result = 0;
            for (int split = 1; split < name.Length && split <= 2; split++)
            {
                var surname = marginals.Family.Interval(name[..split]);
                if (surname.End == 0) continue;
                var given = name[split..];
                result += femaleShare * Joint(surname, marginals.Female.Interval(given)) +
                    (1 - femaleShare) * Joint(surname, marginals.Male.Interval(given));
            }
            return result;
        }

        private static double Joint((double Start, double End) a, (double Start, double End) b) =>
            (a.End - a.Start) * (b.End - b.Start);
    }
}
