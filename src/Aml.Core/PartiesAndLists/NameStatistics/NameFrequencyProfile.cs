using System.Globalization;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.NameStatistics;

public sealed record NameFrequencyProfile(CountryCode Country, Func<string, bool> Qualifies, Func<string, string, bool> Agree,
    Func<string, IReadOnlyList<(string Surname, string Given)>> Readings, Func<string, string, string> Join, string Source,
    Func<IEnumerable<string>> Lines, int Population, Func<int, string> GivenTable)
{
    private const int ShownDecimals = 1;

    private readonly Lazy<NameTables> tables = new(() => NameTables.Parse(Lines()));

    public NameTables Tables => tables.Value;

    public NameEstimate? Estimate(string name, Gender? gender, double dependenceFactor)
    {
        var sex = gender switch { Gender.Male => 'M', Gender.Female => 'F', _ => NameTables.NoGender };
        var readings = sex == NameTables.NoGender ? [] : Readings(name);
        var most = readings.Select(r => Estimate(r, sex, dependenceFactor)).MaxBy(e => e.Namesakes);
        return most is null ? null : most with
        {
            FullTableName = readings.Select(r => Join(r.Surname, r.Given)).Prepend(name).Select(NameTables.Key).FirstOrDefault(k => Tables.Contains(NameTables.Full, sex, k)),
        };
    }

    private NameEstimate Estimate((string Surname, string Given) reading, char sex, double dependenceFactor)
    {
        var givenKey = NameTables.Key(reading.Given);
        var (surname, surnameListed, surnameRows) = Tables.Holders(NameTables.Surname, NameTables.NoGender, NameTables.Key(reading.Surname));
        var (given, givenListed, givenRows) = Tables.Holders(GivenTable(givenKey.EnumerateRunes().Count()), sex, givenKey);
        return new(reading.Surname, reading.Given, surname, surnameListed, surnameRows, given, givenListed, givenRows, FullTableName: null,
            Math.Round(dependenceFactor * surname * given / Population, ShownDecimals, MidpointRounding.AwayFromZero));
    }
}

public sealed class NameTables
{
    public const string Surname = "SURNAME";
    public const string Full = "FULL";
    public const char NoGender = ' ';

    private readonly Dictionary<(string Kind, char Gender, string Name), int> table;
    private readonly Dictionary<(string Kind, char Gender), (int Fewest, int Rows)> bound;

    private NameTables(List<(string Kind, char Gender, string Name, int Holders)> rows)
    {
        table = rows.GroupBy(r => (r.Kind, r.Gender, r.Name)).ToDictionary(g => g.Key, g => g.Sum(r => r.Holders));
        bound = rows.GroupBy(r => (r.Kind, r.Gender)).ToDictionary(g => g.Key, g => (g.Min(r => r.Holders), g.Count()));
    }

    public static NameTables Parse(IEnumerable<string> lines) =>
        new([.. lines.Select(l => l.Split('\t')).Select(c =>
            (c[0], c[1].Length == 0 ? NoGender : c[1][0], Key(c[2]), int.Parse(c[3], CultureInfo.InvariantCulture)))]);

    public static string Key(string name) => NameComparison.NameKey(name, foldVariants: true);

    public (int Holders, bool Listed, int TableRows) Holders(string kind, char gender, string key)
    {
        var (fewest, rows) = bound[(kind, gender)];
        return table.TryGetValue((kind, gender, key), out var n) ? (n, true, rows) : (fewest, false, rows);
    }

    public bool Contains(string kind, char gender, string key) => table.ContainsKey((kind, gender, key));
}

public static class NameFrequencyProfiles
{
    private const int LongestSurname = 2;

    public static readonly NameFrequencyProfile Taiwan = new(CountryCode.Taiwan,
        Qualifies: n => NameComparison.IsName(n) && n.Trim().EnumerateRunes().All(CjkText.IsHanIdeograph) && NativeNameForms.IsCompleteNativeName(n) && NameTables.Key(n).Length > 0,
        Agree: (a, b) => string.Equals(NameTables.Key(a), NameTables.Key(b), StringComparison.Ordinal),
        Readings: TaiwanReadings,
        Join: (surname, given) => surname + given,
        Source: "tw-name-statistics.txt",
        Lines: () => EmbeddedTables.Lines("tw-name-statistics.txt"),
        Population: 23_373_283,
        GivenTable: length => length == 1 ? "SINGLE" : "GIVEN");

    private static List<(string Surname, string Given)> TaiwanReadings(string name)
    {
        var r = NameTables.Key(name).EnumerateRunes().Select(x => x.ToString()).ToArray();
        return [.. Enumerable.Range(0, r.Length).SelectMany(at => Enumerable.Range(1, LongestSurname)
            .Where(length => at + length < r.Length)
            .Select(length => (string.Concat(r[at..(at + length)]), string.Concat(r[(at + length)..]))))];
    }
}
