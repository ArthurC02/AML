using System.Globalization;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.NameStatistics;

public sealed record NameFrequencyProfile(CountryCode Country, Func<string, bool> Qualifies, Func<string, string, bool> Agree,
    Func<string, IReadOnlyList<(string Surname, string Given)>> Readings, Func<string, string, string> Join, string Source,
    Func<IEnumerable<string>> Lines, int Population, Func<int, NameTable> GivenTable)
{
    private const int ShownDecimals = 1;

    private readonly Lazy<NameTables> tables = new(() => NameTables.Parse(Lines()));

    public NameTables Tables => tables.Value;

    public NameEstimate? Estimate(string name, Gender? gender, double dependenceFactor)
    {
        if (gender is not { } stated) return null;
        var readings = Readings(name);
        var most = readings.Select(r => Estimate(r, stated, dependenceFactor)).MaxBy(e => e.Namesakes);
        return most is null ? null : most with
        {
            FullTableName = readings.Select(r => Join(r.Surname, r.Given)).Prepend(name).Select(n => NameComparison.NameKey(n, foldVariants: true))
                .FirstOrDefault(key => Tables.Contains(NameTable.Full, stated, key)),
        };
    }

    private NameEstimate Estimate((string Surname, string Given) reading, Gender gender, double dependenceFactor)
    {
        var givenKey = NameComparison.NameKey(reading.Given, foldVariants: true);
        var (surname, surnameListed, surnameRows) = Tables.Holders(NameTable.Surname, gender: null, NameComparison.NameKey(reading.Surname, foldVariants: true));
        var (given, givenListed, givenRows) = Tables.Holders(GivenTable(givenKey.EnumerateRunes().Count()), gender, givenKey);
        return new(reading.Surname, reading.Given, surname, surnameListed, surnameRows, given, givenListed, givenRows, FullTableName: null,
            Math.Round(dependenceFactor * surname * given / Population, ShownDecimals, MidpointRounding.AwayFromZero));
    }
}

public enum NameTable { Surname, TwoCharacterGiven, OneCharacterGiven, Full }

public sealed class NameTables
{
    private readonly Dictionary<(NameTable Kind, Gender? Gender, string Name), int> table;
    private readonly Dictionary<(NameTable Kind, Gender? Gender), (int Fewest, int Rows)> bound;
    private readonly HashSet<char> givenNameEnds;

    private NameTables(List<(NameTable Kind, Gender? Gender, string Name, int Holders)> rows)
    {
        table = rows.GroupBy(r => (r.Kind, r.Gender, r.Name)).ToDictionary(g => g.Key, g => g.Sum(r => r.Holders));
        bound = rows.GroupBy(r => (r.Kind, r.Gender)).ToDictionary(g => g.Key, g => (g.Min(r => r.Holders), g.Count()));
        givenNameEnds = [.. rows.Where(r => r.Kind == NameTable.TwoCharacterGiven).Select(r => r.Name[^1])];
    }

    public bool EndsGivenName(char last) => givenNameEnds.Contains(NameComparison.NameKey(last.ToString(), foldVariants: true)[0]);

    public static NameTables Parse(IEnumerable<string> lines) =>
        new([.. lines.Select(l => l.Split('\t')).Select(c =>
            (KindOf(c[0]), GenderOf(c[1]), NameComparison.NameKey(c[2], foldVariants: true), int.Parse(c[3], CultureInfo.InvariantCulture)))]);

    private static NameTable KindOf(string code) => code switch
    {
        "SURNAME" => NameTable.Surname,
        "GIVEN" => NameTable.TwoCharacterGiven,
        "SINGLE" => NameTable.OneCharacterGiven,
        "FULL" => NameTable.Full,
        _ => throw new FormatException($"'{code}' is no name table."),
    };

    private static Gender? GenderOf(string code) => code switch
    {
        "" => null,
        "M" => Gender.Male,
        "F" => Gender.Female,
        _ => throw new FormatException($"'{code}' is not the gender of a name table row."),
    };

    public (int Holders, bool Listed, int TableRows) Holders(NameTable kind, Gender? gender, string key)
    {
        var (fewest, rows) = bound[(kind, gender)];
        return table.TryGetValue((kind, gender, key), out var n) ? (n, true, rows) : (fewest, false, rows);
    }

    public bool Contains(NameTable kind, Gender? gender, string key) => table.ContainsKey((kind, gender, key));
}

public static class NameFrequencyProfiles
{
    private const int LongestSurname = 2;

    public static readonly NameFrequencyProfile Taiwan = new(CountryCode.Taiwan,
        Qualifies: n => NameComparison.IsName(n) && n.Trim().EnumerateRunes().All(TextCharacters.IsHanIdeograph) && NativeNameForms.IsCompleteNativeName(n)
            && NameComparison.NameKey(n, foldVariants: true).Length > 0,
        Agree: (a, b) => string.Equals(NameComparison.NameKey(a, foldVariants: true), NameComparison.NameKey(b, foldVariants: true), StringComparison.Ordinal),
        Readings: TaiwanReadings,
        Join: (surname, given) => surname + given,
        Source: "tw-name-statistics.txt",
        Lines: () => EmbeddedTables.Lines("tw-name-statistics.txt"),
        Population: 23_373_283,
        GivenTable: length => length == 1 ? NameTable.OneCharacterGiven : NameTable.TwoCharacterGiven);

    private static List<(string Surname, string Given)> TaiwanReadings(string name)
    {
        var characters = NameComparison.NameKey(name, foldVariants: true).EnumerateRunes().Select(x => x.ToString()).ToArray();
        return [.. Enumerable.Range(0, characters.Length).SelectMany(at => Enumerable.Range(1, LongestSurname)
            .Where(length => at + length < characters.Length)
            .Select(length => (string.Concat(characters[at..(at + length)]), string.Concat(characters[(at + length)..]))))];
    }
}
