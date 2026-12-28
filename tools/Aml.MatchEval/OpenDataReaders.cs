using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Microsoft.VisualBasic.FileIO;

namespace Aml.MatchEval;

internal static partial class OpenData
{
    private static Snapshot ReadOfac(Stream input)
    {
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException();
        if (root.Name.LocalName != "sdnList") throw new InvalidDataException("Unexpected OFAC XML root.");
        var ns = root.Name.Namespace;
        var people = new List<Person>();
        foreach (var entry in root.Elements(ns + "sdnEntry").Where(e => Value(e, "sdnType") == "Individual"))
            AddIndividual(people, entry, ns);
        var pub = (string?)root.Element(ns + "publshInformation")?.Element(ns + "Publish_Date");
        var date = DateOnly.ParseExact(pub ?? "", ["MM/dd/yyyy", "M/d/yyyy"], CultureInfo.InvariantCulture);
        return new(people, date);
    }

    private static string Value(XElement element, string key) => ((string?)element.Element(element.Name.Namespace + key))?.Trim() ?? "";

    private static void AddIndividual(List<Person> people, XElement entry, XNamespace ns)
    {
        string Name(XElement e) => (Value(e, "firstName") + " " + Value(e, "lastName")).Trim();
        List<string> names = [Name(entry), .. entry.Descendants(ns + "aka").Select(Name)];
        var dates = entry.Descendants(ns + "dateOfBirthItem").Select(e => Birth(Value(e, "dateOfBirth"))).OfType<PartialDate>().Distinct().ToArray();
        var countries = entry.Descendants().Where(e => e.Name == ns + "nationality" || e.Name == ns + "citizenship")
            .Select(e => OneCountry(Value(e, "country"))).OfType<string>().Distinct().ToArray();
        var docs = entry.Descendants(ns + "id").Where(e => Value(e, "idType") == "Passport" && Value(e, "idNumber").Length > 0)
            .Select(e => new PartyIdentification("PASSPORT", Value(e, "idNumber"), OneCountry(Value(e, "idCountry")))).ToArray();
        var profile = Profile(people.Count, names, dates, countries, SourceValues.Gender(Value(entry, "gender"))) with { Identifications = docs };
        if (profile.Names.Count > 0) people.Add(new(profile, Value(entry, "lastName")));
    }

    internal static string? OneCountry(string raw) => SourceValues.CountryValues(raw) is ([var code], false) ? code.Alpha2 : null;

    private static PartialDate? Birth(string value)
    {
        if (DateOnly.TryParseExact(value, ["dd MMM yyyy", "d MMM yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return new(d.Year, d.Month, d.Day);
        if (DateOnly.TryParseExact(value, "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
            return new(d.Year, d.Month);
        return value.Length == 4 && value.All(char.IsAsciiDigit) ? PartialDate.Parse(value) : null;
    }

    private static Snapshot ReadCec(Stream input, DateOnly? modified)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, true, Encoding.GetEncoding(950));
        var member = zip.Entries.Single(e => e.FullName.EndsWith("/2022-111年地方公職人員選舉/V1/elcand.csv", StringComparison.Ordinal));
        if (member.Length > 8 * 1024 * 1024) throw new InvalidDataException("Unexpected CEC member size.");
        using var csv = new TextFieldParser(member.Open(), new UTF8Encoding(false, true));
        csv.SetDelimiters(",");
        var people = new List<Person>();
        while (!csv.EndOfData)
        {
            people.Add(Candidate(csv.ReadFields() ?? throw new InvalidDataException(), people.Count));
        }
        return new(people, modified, PrefixOnly: true);
    }

    private static Person Candidate(string[] row, int index)
    {
        if (row.Length < 14 || string.IsNullOrWhiteSpace(row[6])) throw new InvalidDataException("Unexpected CEC schema.");
        var name = row[6].Trim();
        var gender = row[8] switch { "1" => Gender.Male, "2" => Gender.Female, _ => (Gender?)null };
        var birth = CandidateBirth(row[9].Trim());
        var profile = Profile(index, [name], birth.HasValue ? [birth.Value] : [], [], gender);
        string prefix = Aml.Core.PartiesAndLists.NameStatistics.NameFrequencyProfiles.Taiwan.Qualifies(name)
            ? name.EnumerateRunes().First().ToString() : "";
        return new(profile, prefix);
    }

    private static PartialDate? CandidateBirth(string stamp)
    {
        if (stamp.Length is not (3 or 7) || !int.TryParse(stamp.AsSpan(0, 3), out int roc) || roc <= 0) return null;
        int year = 1911 + roc;
        if (stamp.Length == 7 && DateOnly.TryParseExact(year.ToString(CultureInfo.InvariantCulture) + stamp[3..], "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return new(year, d.Month, d.Day);
        return new(year);
    }

    private static Snapshot ReadTaiwan(Stream input, DateOnly? modified)
    {
        using var json = JsonDocument.Parse(input);
        var rows = json.RootElement.EnumerateArray().ToArray();
        var term = rows.Max(r => int.Parse(r.GetProperty("屆期").GetString()!, CultureInfo.InvariantCulture));
        var people = rows.Where(r => int.Parse(r.GetProperty("屆期").GetString()!, CultureInfo.InvariantCulture) == term)
            .Select(r => r.GetProperty("姓名").GetString()?.Trim() ?? "")
            .Where(name => name.Length > 0)
            .Select((name, index) => new Person(Profile(index, [name], [], [], null), name[..1])).ToList();
        return new(people, modified);
    }

    private static SourceProfile Profile(int i, IEnumerable<string> names, PartialDate[] dates, string[] countries, Gender? gender)
        => new(ProfileKey.Of("DJ:" + i.ToString(CultureInfo.InvariantCulture)), gender, names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            dates, countries, [], [], [], [], [], null, [], [], []);
}
