using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.NameStatistics;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Txt;

namespace Aml.MatchEval;

internal static class PopulationWorld
{
    internal static FunnelPopulation Build(int cases, int profiles, int seed, string density, string? tablePath,
        JsonElement config, double dependence) => Build(cases, profiles, seed, density, tablePath, config, dependence, out _);

    internal static FunnelPopulation Build(int cases, int profiles, int seed, string density, string? tablePath,
        JsonElement config, double dependence, out object? audit, bool caseStudy = false, Func<string, Gender?, double?>? scoreShare = null, bool corrected = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cases);
        ArgumentOutOfRangeException.ThrowIfNegative(profiles);
        var table = FunnelData.LoadTable(tablePath);
        if (config.TryGetProperty("residences", out var residences)) table["residences"] = JsonNode.Parse(residences.GetRawText());
        var sampler = density switch
        {
            "population" => new Sampler(table, config.GetProperty("populationCohort").GetProperty("tailSurnameCount").GetInt32(), dependence, corrected),
            "crowded" => null,
            _ => throw new ArgumentException("density must be population or crowded.")
        };
        var result = FunnelData.Generate(cases, profiles, seed, table, sampler, additional: sampler is not null, independentBackground: config.TryGetProperty("residences", out _), caseStudy: caseStudy, corrected: corrected);
        audit = scoreShare == null ? null : sampler?.Audit(result, profiles, scoreShare, config.GetProperty("formula").GetProperty("referenceNameFrequency").GetDouble());
        return result;
    }

    private sealed class Marginal
    {
        private readonly string[] names;
        private readonly double[] end;
        private readonly Dictionary<string, int> positions;

        internal Marginal(Dictionary<string, double> weights, int population)
        {
            names = weights.Keys.Order(StringComparer.Ordinal).ToArray();
            positions = new(names.Length, StringComparer.Ordinal);
            end = new double[names.Length];
            double sum = 0;
            for (int i = 0; i < names.Length; i++)
            {
                positions.Add(names[i], i);
                sum += weights[names[i]];
                Largest = Math.Max(Largest, weights[names[i]] / population);
                end[i] = sum / population;
            }
            if (Math.Abs(end[^1] - 1) > .0000001) throw new InvalidDataException("Population mass mismatch.");
            end[^1] = 1;
        }

        internal double Largest { get; private set; }

        internal string Draw(double u)
        {
            int pos = Array.BinarySearch(end, u);
            return names[Math.Min(pos < 0 ? ~pos : pos + 1, names.Length - 1)];
        }

        internal (double Start, double End) Interval(string name) => positions.TryGetValue(name, out int pos)
            ? (pos == 0 ? 0 : end[pos - 1], end[pos]) : default;
    }

    internal sealed class Sampler
    {
        private readonly Marginal family, maleGiven, femaleGiven;
        private readonly Dictionary<char, string> readings;
        private readonly Dictionary<string, string> wade;
        private readonly double femaleShare, hanShare, removedMass, fullMass;
        private readonly Dictionary<string, double> published;
        private readonly (string Name, bool Female, int End)[] fullRows;
        private readonly int population, surnameListed, maleListed, femaleListed, tailGivenCount;

        internal Sampler(JsonObject table, int tailSurnames, double dependence, bool corrected = false)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tailSurnames);
            if (!double.IsFinite(dependence) || dependence < 1 || dependence > NameFrequencySettings.MaxDependenceFactor)
                throw new ArgumentOutOfRangeException(nameof(dependence));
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

            // The 079 stress tables permute the old surname weights. Apply that same rank permutation to the
            // published holder counts of the affected surnames, leaving total mass and the unlisted mass intact.
            var original = WorldComposition.Load(null)["surnameWeights"]!.AsObject();
            var changed = table["surnameWeights"]!.AsObject();
            string[] Rank(JsonObject weights) => original.Select(p => p.Key).Where(familyHead.ContainsKey)
                .OrderByDescending(k => weights[k]!.GetValue<double>()).ThenBy(k => k, StringComparer.Ordinal).ToArray();
            var holders = Rank(original).Select(k => familyHead[k]).ToArray();
            var shifted = Rank(changed);
            for (int i = 0; i < shifted.Length; i++) familyHead[shifted[i]] = holders[i];

            var glyphs = rows.Where(r => r[0] is "GIVEN" or "SINGLE" or "SURNAME" or "FULL")
                .SelectMany(r => r[2]).Distinct().Order().ToArray();
            readings = glyphs.ToDictionary(c => c, c => Romanization.ReadingKeys(c.ToString()) is [var first, ..] ? first : c.ToString());
            using var stream = typeof(Romanization).Assembly.GetManifestResourceStream("romanization.txt") ?? throw new InvalidDataException();
            using var reader = new StreamReader(stream);
            wade = new(StringComparer.Ordinal);
            while (reader.ReadLine() is { } line)
                if (line.Length > 0 && line[0] != '#')
                {
                    var parts = line.Split('\t');
                    wade.TryAdd(parts[0], parts[1].Split('/')[0]);
                }
            var pairs = (from first in glyphs from second in glyphs select string.Concat(first, second)).ToArray();
            var tails = glyphs.Select(c => c.ToString()).Concat(pairs).Where(n => !familyHead.ContainsKey(n)).Take(tailSurnames).ToArray();
            if (tails.Length != tailSurnames) throw new ArgumentException("Tail surname count exceeds the available synthetic combinations.");
            var givenTail = pairs.Where(n => !male.ContainsKey(n) && !female.ContainsKey(n)).ToArray();
            tailGivenCount = givenTail.Length;
            family = Complete(familyHead, tails, population);
            maleGiven = Complete(male, givenTail, population - femaleN, corrected);
            femaleGiven = Complete(female, givenTail, femaleN, corrected);
            var full = rows.Where(r => r[0] == "FULL").ToArray();
            published = Counts(full);
            int cumulative = 0;
            fullRows = full.Select(r => (r[2], r[1] == "F", cumulative += int.Parse(r[3], CultureInfo.InvariantCulture))).ToArray();
            fullMass = (double)cumulative / population;
            removedMass = published.Keys.Sum(IndependentProbability);
            if (fullMass >= hanShare || removedMass >= 1 || fullRows.Length == 0)
                throw new InvalidDataException("Invalid published full-name mass.");
            MaximumMass = Math.Max(published.Values.Max() / population, 2 * family.Largest * Math.Max(maleGiven.Largest, femaleGiven.Largest)
                * (hanShare - fullMass) / (1 - removedMass));
        }

        private static Dictionary<string, double> Counts(IEnumerable<string[]> rows) => rows.GroupBy(r => r[2], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(r => double.Parse(r[3], CultureInfo.InvariantCulture)), StringComparer.Ordinal);

        private static Marginal Complete(Dictionary<string, double> counts, string[] tails, int size, bool twoCharacter = false)
        {
            double residual = size - counts.Values.Sum();
            if (residual <= 0 || tails.Length == 0) throw new InvalidDataException("No population mass for the unlisted names.");
            // Descending rank curve with the last listed count and one as its endpoints.
            double top = twoCharacter ? counts.Where(kv => kv.Key.Length == 2).Min(kv => kv.Value) : counts.Values.Min();
            double minimum = top + tails.Length - 1, maximum = top * (tails.Length - 1) + 1;
            if (tails.Length < 2 || residual < minimum || residual > maximum)
                throw new InvalidDataException("Requested tail cannot contain residual mass with the stated endpoints.");
            if (residual == minimum || residual == maximum)
            {
                for (int i = 0; i < tails.Length; i++) counts.Add(tails[i], i == 0 || residual == maximum && i < tails.Length - 1 ? top : 1);
                return new(counts, size);
            }
            double lo = 0, hi = 1;
            double Weight(int i, double exponent) => 1 + (top - 1) * Math.Pow(1d - (double)i / (tails.Length - 1), exponent);
            double Total(double exponent) => Enumerable.Range(0, tails.Length).Sum(i => Weight(i, exponent));
            while (Total(hi) > residual) hi *= 2;
            for (int k = 0; k < 44; k++)
            {
                double mid = (lo + hi) / 2;
                if (Total(mid) > residual) lo = mid; else hi = mid;
            }
            for (int i = 0; i < tails.Length; i++) counts.Add(tails[i], Weight(i, hi));
            return new(counts, size);
        }

        internal WorldOrdinary.Name Draw(Random rng)
        {
            bool female;
            string surname, given;
            if (rng.NextDouble() < fullMass / hanShare)
            {
                int ticket = rng.Next(fullRows[^1].End);
                var row = fullRows.First(r => r.End > ticket);
                female = row.Female;
                surname = row.Name[..1];
                given = row.Name[1..];
            }
            else
            {
                do
                {
                    female = rng.NextDouble() < femaleShare;
                    surname = family.Draw(rng.NextDouble());
                    given = (female ? femaleGiven : maleGiven).Draw(rng.NextDouble());
                } while (published.ContainsKey(surname + given));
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

        private readonly Dictionary<string, double> styleMass = new(StringComparer.Ordinal);
        internal void RememberStyle(string name, double probability) => styleMass[name] = probability;

        internal double MaximumMass { get; }

        internal double Probability(string name) => published.TryGetValue(name, out var count) ? count / population :
            styleMass.GetValueOrDefault(name) + (hanShare - fullMass) * IndependentProbability(name) / (1 - removedMass);

        private double IndependentProbability(string name)
        {
            double result = 0;
            for (int split = 1; split < name.Length && split <= 2; split++)
            {
                var surname = family.Interval(name[..split]);
                if (surname.End == 0) continue;
                var given = name[split..];
                result += femaleShare * Joint(surname, femaleGiven.Interval(given)) +
                    (1 - femaleShare) * Joint(surname, maleGiven.Interval(given));
            }
            return result;
        }

        private static double Joint((double Start, double End) a, (double Start, double End) b) =>
            (a.End - a.Start) * (b.End - b.Start);

        internal object Audit(FunnelPopulation world, int independent, Func<string, Gender?, double?> scoreShare, double fallback)
        {
            var counts = world.Queries.Select(q => q.Subject.Names is [var first, ..] ? first : string.Empty).Distinct(StringComparer.Ordinal)
                .ToDictionary(n => n, _ => 0, StringComparer.Ordinal);
            foreach (var p in world.Profiles.Skip(world.Profiles.Count - independent))
                if (counts.TryGetValue(p.Names[0], out var n)) counts[p.Names[0]] = n + 1;
            List<double> ratios = [];
            foreach (var p in world.Profiles.TakeLast(independent))
            {
                string name = p.Names[0];
                double sampler = Probability(name);
                if (sampler <= 0) continue;
                double assumed = world.Facts != null && !world.Facts[p.ProfileKey].HanStyle ? 0 : scoreShare(name, p.Gender) ?? 0;
                ratios.Add((assumed > 0 ? assumed : fallback) / sampler);
            }
            ratios.Sort();
            double? Q(double f) => ratios.Count == 0 ? null : ratios[(int)Math.Ceiling(ratios.Count * f) - 1];
            double expected = 0;
            long actual = 0;
            foreach (var q in world.Queries)
            {
                string name = q.Subject.Names is [var first, ..] ? first : string.Empty;
                expected += independent * Probability(name);
                actual += counts[name];
            }
            return new
            {
                population,
                independent,
                scorerToSampler = new { compared = ratios.Count, p05 = Q(.05), median = Q(.5), p95 = Q(.95) },
                surnameListed,
                maleListed,
                femaleListed,
                tailGivenCount,
                fullNamesByRank = published.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Select((p, i) => new { rank = i + 1, published = p.Value, expected = Probability(p.Key) * population }),
                primaryExactExpectedPairs = expected,
                primaryExactObservedPairs = actual
            };
        }
    }

    internal sealed record BackgroundTemplate(SourceProfile Profile, NewsItem? News)
    {
        internal static BackgroundTemplate For(string category)
        {
            var person = new WorldFields { Names = ["合成人名"] };
            var input = TxtCaseReader.ReadFiles(WorldExport.Files(new(person, [person], [true]), category));
            return new(input.Profiles.Values.Single(), input.NewsByProfileId.Values.SingleOrDefault() is [var item] ? item : null);
        }
    }

    internal static SourceProfile Background(WorldFields f, int index, BackgroundTemplate template, Dictionary<string, IReadOnlyList<NewsItem>> news, bool addressCountry = false)
    {
        static PartialDate Dob(string date) => new(int.Parse(date.AsSpan(0, 4), CultureInfo.InvariantCulture),
            date.Length >= 7 ? int.Parse(date.AsSpan(5, 2), CultureInfo.InvariantCulture) : null,
            date.Length == 10 ? int.Parse(date.AsSpan(8, 2), CultureInfo.InvariantCulture) : null);
        static string Country(string country) => SourceValues.Country(country) ?? throw new InvalidDataException("Unmapped generated country.");
        var docs = f.DocNumber is null ? Array.Empty<Document>() : [new Document(f.DocType switch
        {
            "National ID" => "TW_NATIONAL_ID", "Resident Certificate" => "TW_RESIDENT_CERTIFICATE", "Passport" => "PASSPORT",
            _ => throw new InvalidDataException("Unmapped generated document.")
        }, f.DocNumber, Country(f.DocCountry!))];
        var id = index.ToString("D6", CultureInfo.InvariantCulture);
        var key = ProfileKeys.KeyOf(id);
        var text = f.Names[0] + f.Narrative;
        ProfileNotes? notes = null;
        if (template.News is { } article)
            news.Add(key, [article with { ProfileId = id, Text = article.Title + "\n" + text }]);
        else if (f.Narrative is not null)
            notes = new("Profile: " + text, key, [new("Profile", text)]);
        IReadOnlyList<string> findings = (f.Dobs.Length > 1, f.Title is not null && f.Employer is null) switch
        {
            (true, true) => [Findings.ProfileMultipleDob, TxtCaseReader.PlaceholderDash + ":職位.機構"],
            (true, false) => [Findings.ProfileMultipleDob],
            (false, true) => [TxtCaseReader.PlaceholderDash + ":職位.機構"],
            _ => []
        };
        return new(key,
            f.Gender switch { "Male" => Gender.Male, "Female" => Gender.Female, _ => null }, f.Names,
            Array.ConvertAll(f.Dobs, Dob), Array.ConvertAll(f.Countries, Country), WorldExport.HasTaiwanAddress(addressCountry, f.Address) ? ["TW"] : [], template.Profile.Categories, [],
            f.Employer is null && f.Title is null ? [] : [new(f.Title ?? "-", f.Employer ?? "", null)],
            [], template.Profile.OfficialList, findings, [], docs, f.Address is null ? [] : [f.Address],
            OtherIdentifiers: [], AllegationCountries: [], ResidenceCountries: [], Notes: notes);
    }
}
