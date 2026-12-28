namespace Aml.MatchEval;

internal static partial class PopulationWorld
{
    internal sealed partial class Sampler
    {
        private static Dictionary<string, int> NameCounts(FunnelPopulation world, int independent)
        {
            var counts = world.Queries.Select(q => q.Subject.Names is [var first, ..] ? first : string.Empty).Distinct(StringComparer.Ordinal)
                .ToDictionary(n => n, _ => 0, StringComparer.Ordinal);
            foreach (var p in world.Profiles.TakeLast(independent).Where(p => counts.ContainsKey(p.Names[0])))
                counts[p.Names[0]]++;
            return counts;
        }

        internal object Audit(FunnelPopulation world, Settings settings)
        {
            var independent = settings.Profiles;
            var counts = NameCounts(world, independent);
            var ratios = SamplerRatios(world, settings);
            double? Q(double f) => ratios.Count == 0 ? null : ratios[(int)Math.Ceiling(ratios.Count * f) - 1];
            double expected = world.Queries.Sum(q => independent * Probability(q.Subject.Names is [var first, ..] ? first : string.Empty));
            long actual = world.Queries.Sum(q => counts[q.Subject.Names is [var first, ..] ? first : string.Empty]);
            return new
            {
                population,
                independent,
                scorerToSampler = new { compared = ratios.Count, p05 = Q(.05), median = Q(.5), p95 = Q(.95) },
                surnameListed,
                maleListed,
                femaleListed,
                tailGivenCount = marginals.TailGiven,
                fullNamesByRank = fullData.Published.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Select((p, i) => new { rank = i + 1, published = p.Value, expected = Probability(p.Key) * population }),
                primaryExactExpectedPairs = expected,
                primaryExactObservedPairs = actual
            };
        }

        private List<double> SamplerRatios(FunnelPopulation world, Settings settings)
        {
            var independent = settings.Profiles;
            var fallback = settings.Config.GetProperty("referenceNameFrequency").GetDouble();
            List<double> ratios = [];
            foreach (var p in world.Profiles.TakeLast(independent))
            {
                string name = p.Names[0];
                double sampler = Probability(name);
                if (sampler <= 0) continue;
                double assumed = world.Facts != null && !world.Facts[p.ProfileKey.ToString()].HanStyle ? 0 : settings.ScoreShare(name, p.Gender) ?? 0;
                ratios.Add((assumed > 0 ? assumed : fallback) / sampler);
            }
            ratios.Sort();
            return ratios;
        }
    }
}
