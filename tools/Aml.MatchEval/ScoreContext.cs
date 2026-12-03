using System.Globalization;
using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed record Presence(double Place, double Year, double Historical, double Office, double Title);

    // The generator owns a person's unobserved attributes before the bank and list export them.
    // This projection receives only the Profile, its source list and those attributes.
    private static Dictionary<string, ProfileContext> ScoreProfiles(FunnelPopulation population, int seed, DateOnly date, JsonElement settings)
    {
        var presence = settings.GetProperty("presence").Deserialize<Dictionary<string, Presence>>(BankJson)!;
        var rng = new Random(seed ^ 0x4090);
        var placeChange = settings.GetProperty("placeChange").GetDouble();
        string alt = settings.GetProperty("alternatePlace").GetString()!, second = settings.GetProperty("secondAlternatePlace").GetString()!;
        var yearError = settings.GetProperty("yearError").GetDouble();
        int maxGap = settings.GetProperty("maximumYearError").GetInt32();
        var reissue = settings.GetProperty("passportReissue").GetDouble();
        var titleError = settings.GetProperty("titleError").GetDouble();
        int adult = settings.GetProperty("minimumOfficeAge").GetInt32();
        var facts = population.Facts ?? throw new InvalidDataException("Synthetic context requires the corrected world.");
        var source = population.Attachments ?? throw new InvalidDataException("Synthetic context requires source list types.");
        Dictionary<string, ProfileContext> contexts = [];
        foreach (var profile in population.Profiles)
        {
            var key = profile.ProfileKey;
            var fact = facts[key];
            if (fact.Person is not { } person || fact.ProfileBirth is not { } birth) continue;
            var rates = presence[source[key].List];
            var country = SourceValues.Country(person.Country) ?? throw new InvalidDataException("Unknown generated nationality.");
            string? place = null;
            if (rng.NextDouble() < rates.Place) place = rng.NextDouble() < placeChange ? country == alt ? second : alt : country;
            int? year = null;
            if (rng.NextDouble() < rates.Year)
                year = birth.Year - (rng.NextDouble() < yearError ? rng.Next(1, maxGap + 1) : 0);
            Document? document = null;
            if (rng.NextDouble() < rates.Historical)
            {
                string type = person.DocType switch
                {
                    "Passport" => "PASSPORT",
                    "National ID" => "TW_NATIONAL_ID",
                    "Resident Certificate" => "TW_RESIDENT_CERTIFICATE",
                    _ => throw new InvalidDataException("Unknown generated document type.")
                };
                var number = person.DocNumber;
                if (type == "PASSPORT" && rng.NextDouble() < reissue)
                    do { number = rng.Next(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture); } while (number == person.DocNumber);
                document = new(type, number, SourceValues.Country(person.DocCountry));
            }
            int? office = null;
            if (birth.AddYears(adult) <= date && rng.NextDouble() < rates.Office)
                office = rng.Next(birth.Year + adult, date.Year + 1);
            Gender? title = null;
            if (profile.Gender == null && rng.NextDouble() < rates.Title)
                title = person.Female ^ (rng.NextDouble() < titleError) ? Gender.Female : Gender.Male;
            contexts.Add(key, new(place, year, document, office, title));
        }
        return contexts;
    }

    internal static void CheckScoreContext()
    {
        var table = FunnelData.LoadTable(null);
        var world = FunnelData.Generate(2, 64, 191, table, null, caseStudy: true, corrected: true);
        foreach (var kind in new[] { "twins-near-name", "namesakes-same-birthday", "duplicate-national-id", "two-valid-ids", "competing-profiles" })
        {
            var rng = new Random(191);
            for (int i = 0; i < 16; i++)
            {
                var fixture = WorldEdge.Generate(kind, "PEP", rng, table);
                var other = fixture.Profiles[^1];
                if (other.Person!.Female != (other.Gender == "Female") || other.Person.Country != other.Countries[0] ||
                    other.DocNumber != null && other.Person.DocNumber != other.DocNumber ||
                    kind is "twins-near-name" or "namesakes-same-birthday" or "competing-profiles" && other.PersonBirth != fixture.Customer.PersonBirth)
                    throw new InvalidDataException("Namesake demographics or document belongs to a different generated person.");
            }
        }
        var date = new DateOnly(2026, 11, 26);
        using var settings = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "score-context.json")));
        var original = ScoreProfiles(world, 77, date, settings.RootElement);
        var blind = ScoreProfiles(world with { Queries = [] }, 77, date, settings.RootElement);
        if (original.Count == 0 || original.Count != blind.Count || original.Any(x => blind[x.Key] != x.Value))
            throw new InvalidDataException("Profile context changed with query ownership.");
        var calendar = new CalendarExposure();
        var subject = world.Queries[0].Subject with { DateOfBirth = new(1980, 3, 7) };
        var profile = world.Profiles[0] with { DatesOfBirth = [new(1991, 3, 7), new(1991, 3, 7), new(1980, 7, 3), new(1991)] };
        calendar.Add(subject, profile, 1, date);
        calendar.Add(subject with { DateOfBirth = null }, profile, 1, date);
        var report = JsonSerializer.SerializeToElement(calendar.Report());
        var strangers = report.GetProperty("stranger");
        if (strangers.GetProperty("Pairs").GetInt32() != 2 || strangers.GetProperty("ComparablePairs").GetInt32() != 1 ||
            strangers.GetProperty("FullDateComparisons").GetInt32() != 2 || strangers.GetProperty("PairsWithPattern").GetInt32() != 1 ||
            strangers.GetProperty("ComparisonsWithPattern").GetInt32() != 1 ||
            report.GetProperty("theoreticalRatePerFullDateComparison").GetDouble() is < .000071 or > .000073)
            throw new InvalidDataException("Calendar exposure counts or reference rate changed.");
    }

    internal sealed class CalendarExposure
    {
        private readonly int firstYear, lastYear;
        internal CalendarExposure(string? worldTable = null)
        {
            var table = FunnelData.LoadTable(worldTable);
            firstYear = table["firstYear"]!.GetValue<int>();
            lastYear = table["lastYear"]!.GetValue<int>();
        }

        private sealed class Counts
        {
            public long Pairs { get; set; }
            public long ComparablePairs { get; set; }
            public long PairsWithPattern { get; set; }
            public long FullDateComparisons { get; set; }
            public long ComparisonsWithPattern { get; set; }
        }

        private readonly Counts same = new(), stranger = new(), unknown = new();

        internal void Add(ScreenedSubject subject, SourceProfile profile, int truth, DateOnly asOf)
        {
            var count = truth switch { 0 => same, 1 => stranger, _ => unknown };
            count.Pairs++;
            if (subject.DateOfBirth is not { Day: not null } a || !a.IsRealDate(asOf)) return;
            bool comparable = false, hasPattern = false;
            foreach (var b in profile.DatesOfBirth.Distinct())
            {
                if (b.Day is null || !b.IsRealDate(asOf)) continue;
                comparable = true;
                count.FullDateComparisons++;
                if (!CalendarGap(a, b, asOf)) continue;
                hasPattern = true;
                count.ComparisonsWithPattern++;
            }
            if (comparable) count.ComparablePairs++;
            if (hasPattern) count.PairsWithPattern++;
        }

        internal object Report()
        {
            long span = new DateOnly(lastYear, 12, 31).DayNumber - new DateOnly(firstYear, 1, 1).DayNumber + 1L;
            long matching = 0;
            foreach (int offset in EvidenceBuilder.CalendarYearOffsets)
                for (int y = firstYear; y + offset <= lastYear; y++)
                    matching += 2L * (DateTime.IsLeapYear(y) && DateTime.IsLeapYear(y + offset) ? 366 : 365);
            return new
            {
                same,
                stranger,
                unknown,
                firstYear,
                lastYear,
                theoreticalRatePerFullDateComparison = matching / (double)(span * span)
            };
        }
    }
}
