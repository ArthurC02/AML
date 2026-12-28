using System.Globalization;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static partial class WorldOrdinary
{
    internal static string NationalId(Random rng, bool female)
    {
        string digits = (female ? "2" : "1") + rng.Next(10_000_000).ToString("D7", CultureInfo.InvariantCulture);
        int sum = 1; // A = 10
        for (int i = 0; i < digits.Length; i++) sum += (digits[i] - '0') * (8 - i);
        return "A" + digits + (10 - sum % 10) % 10;
    }

    private static DateOnly BirthDate(JsonObject table, Random rng)
    {
        var first = new DateOnly(table["firstYear"]!.GetValue<int>(), 1, 1);
        var end = new DateOnly(table["lastYear"]!.GetValue<int>(), 12, 31);
        return first.AddDays(rng.Next(end.DayNumber - first.DayNumber + 1));
    }

    private static WorldFields Person(Name name, JsonObject table, Random rng)
    {
        var female = name.Female ?? Chance(table, "femaleChance", rng);
        var born = BirthDate(table, rng);
        var (type, number) = Document(table["documentWeights"]![name.Country == "Taiwan" ? "Taiwan" : "other"]!, female, rng);
        return new()
        {
            PersonBirth = born,
            PersonFemale = female,
            HanStyle = name.Han,
            Names = Two(name.Main, name.Alternative),
            Dobs = [Date(born)],
            Countries = [name.Country],
            Gender = female ? "Female" : "Male",
            DocType = type,
            DocNumber = number,
            DocCountry = type == "Resident Certificate" ? "Taiwan" : name.Country,
            Address = Pick(table["residences"]!, rng) + rng.Next(1, 200).ToString(CultureInfo.InvariantCulture) + "號",
            Employer = Pick(table["employers"]!, rng),
            Title = Pick(table["titles"]!, rng)
        };
    }

    private static (string Type, string Number) Document(JsonNode weights, bool female, Random rng)
    {
        var type = Draw(weights, rng);
        var number = type switch
        {
            "National ID" => NationalId(rng, female),
            "Resident Certificate" => ResidentId(rng, female),
            "Passport" => rng.Next(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException("Unknown document type.")
        };
        return (type, number);
    }

    private static string ResidentId(Random rng, bool female)
    {
        var digits = (female ? "9" : "8") + rng.Next(10_000_000).ToString("D7", CultureInfo.InvariantCulture);
        int sum = 1;
        for (int i = 0; i < digits.Length; i++) sum += (digits[i] - '0') * (8 - i);
        return "A" + digits + (10 - sum % 10) % 10;
    }

    internal static WorldCase Base(string list, Random rng, NameSource source)
    {
        var table = source.Table;
        var p = Person(MakeName(source, rng), table, rng);
        return new(p, [p with { Narrative = p.Names[0] + table["narratives"]![list]!.GetValue<string>() }], [true]);
    }

    private static WorldFields Bank(WorldFields p, JsonObject table, Random rng)
    {
        var fields = table["bankPresence"]!;
        bool Has(string key) => Chance(fields, key, rng);
        var doc = Has("doc");
        return p with
        {
            Names = Has("alias") ? p.Names : [p.Names[0]],
            Dobs = Has("dob") ? p.Dobs : [],
            Gender = Has("gender") ? p.Gender : null,
            Countries = Has("country") ? p.Countries : [],
            DocType = doc ? p.DocType : null,
            DocNumber = doc ? p.DocNumber : null,
            DocCountry = doc ? p.DocCountry : null,
            Address = Has("address") ? p.Address : null,
            Employer = Has("employer") ? p.Employer : null,
            Title = Has("title") ? p.Title : null
        };
    }

    private static string[] ProfileDates(string birth, JsonNode fields, Random rng)
    {
        var dates = Dates(birth, fields, rng);
        if (dates.Length == 0 || !Chance(fields, "extraDate", rng)) return dates;
        return [.. dates, Date(DateOnly.ParseExact(birth, "yyyy/MM/dd", CultureInfo.InvariantCulture).AddYears(-1))];
    }

    internal sealed record ProfileSource(string List, JsonObject Table);

    private static WorldFields Profile(WorldFields p, ProfileSource source, Random rng)
    {
        var (list, table) = source;
        var fields = table["listPresence"]![list]!;
        bool Has(string key) => Chance(fields, key, rng);
        var dates = ProfileDates(p.Dobs[0], fields, rng);
        bool doc = Has("doc");
        var extra = table["otherCitizenship"]!.GetValue<string>();
        return p with
        {
            Names = Has("alias") ? p.Names : [p.Names[0]],
            Dobs = dates,
            Gender = Has("gender") ? p.Gender : null,
            Countries = Countries(p, extra, Has),
            DocType = doc ? p.DocType : null,
            DocNumber = doc ? p.DocNumber : null,
            DocCountry = doc ? p.DocCountry : null,
            Address = Has("address") ? p.Address : null,
            Employer = Has("employer") ? p.Employer : null,
            Title = Has("title") ? p.Title : null,
            Narrative = Has("narrative") ? table["narratives"]![list]!.GetValue<string>() : null
        };
    }

    private static string[] Countries(WorldFields p, string extra, Func<string, bool> has)
    {
        if (!has("country")) return [];
        return has("secondCitizenship") ? Two(p.Countries[0], extra) : p.Countries;
    }

    private static string[] Dates(string date, JsonNode fields, Random rng)
    {
        var dob = rng.NextDouble();
        var day = fields["day"]!.GetValue<double>();
        var month = day + fields["month"]!.GetValue<double>();
        var year = month + fields["year"]!.GetValue<double>();
        if (day < 0 || month < day || year < month || year > 1) throw new InvalidDataException("Invalid date precision weights.");
        if (dob < day) return [Chance(fields, "januaryPlaceholder", rng) ? date[..4] + "/01/01" : date];
        if (dob < month) return [date[..7]];
        return dob < year ? [date[..4]] : [];
    }

    internal static WorldCase DropEdgeFields(WorldCase c, ProfileSource source, Random rng)
    {
        WorldFields Apply(WorldFields p, bool bank)
        {
            var mask = bank ? Bank(Complete(p), source.Table, rng) : Profile(Complete(p), source, rng);
            bool doc = mask.DocNumber != null;
            return p with
            {
                Names = p.Names.Take(mask.Names.Length == 1 ? 1 : p.Names.Length).ToArray(),
                Dobs = mask.Dobs.Length == 0 ? [] : p.Dobs.Select(d => d.Length == 10 && mask.Dobs[0].Length < 10 ? d[..mask.Dobs[0].Length] : d).ToArray(),
                Gender = mask.Gender == null ? null : p.Gender,
                Countries = mask.Countries.Length == 0 ? [] : p.Countries,
                DocNumber = doc ? p.DocNumber : null,
                DocType = doc ? p.DocType : null,
                DocCountry = doc ? p.DocCountry : null,
                Address = mask.Address == null ? null : p.Address,
                Employer = mask.Employer == null ? null : p.Employer,
                Title = mask.Title == null ? null : p.Title,
                Narrative = !bank && mask.Narrative == null ? null : p.Narrative
            };
        }
        return new(Apply(c.Customer, true), c.Profiles.Select(p => Apply(p, false)).ToArray(), c.Truth);
    }

    private static WorldFields Complete(WorldFields p) =>
        p with
        {
            Dobs = ["1970/06/15"],
            DocNumber = "fixture",
            Names = ["primary", "alias"],
            Countries = ["Taiwan"],
            Gender = "present",
            Address = "present",
            Employer = "present",
            Title = "present"
        };

    internal static WorldFields PopulationBackground(string list, Random rng, NameSource source) =>
        Profile(Person(MakeName(source, rng), source.Table, rng), new(list, source.Table), rng);

    private static string ChangeLast(string s) => s[..^1] + (s[^1] - '0' + 1) % 10;
    private static WorldFields Passport(WorldFields p, Random rng, string country)
    {
        string number = rng.Next(100_000_000, 999_999_999).ToString(CultureInfo.InvariantCulture);
        return p with
        {
            DocType = "Passport",
            DocCountry = country,
            DocNumber = number,
        };
    }
}
