using System.Globalization;
using System.Text;
using Aml.Core.Identity;
using Aml.Core.Normalization;

namespace Aml.Core.NameStatistics;

/// <summary>
/// What one country's published name statistics are, as structure: which of a person's names they describe, when two such
/// names are the same name, every plausible reading of a full name as surname and given part, how a surname and a given
/// part join into the full name the full-name table lists, the tables and the population they count, and which table holds
/// a given part of a given length. No judgement number is here: those are <see cref="NameFrequencySettings"/>. Adding a
/// country is one profile and one data file (identity-adjudication.md#direct-name-and-birth-match).
/// </summary>
/// <param name="Country">ISO 3166-1 alpha-2 code the statistics describe.</param>
/// <param name="Qualifies">The name, as written, is of the form the statistics count (TW: contiguous Han ideographs only).</param>
/// <param name="Agree">Two qualifying names are the same name written the same way (TW: equal variant-folded keys, in order).</param>
/// <param name="Readings">Every plausible (surname, given) reading of a qualifying name; none when it cannot be read (then it cannot be estimated).</param>
/// <param name="Join">The full name a surname and a given part make, in the country's own order, as the full-name table lists it.</param>
/// <param name="Source">The tables' resource name (shown, not read): Data/&lt;name&gt; in Aml.Core.</param>
/// <param name="Lines">The table rows, kind TAB gender TAB name TAB holders (<see cref="NameTables"/>).</param>
/// <param name="Population">The population the tables count.</param>
/// <param name="GivenTable">The table kind that holds a given part of this many characters (after the comparison key's folding).</param>
public sealed record NameFrequencyProfile(string Country, Func<string, bool> Qualifies, Func<string, string, bool> Agree,
    Func<string, IReadOnlyList<(string Surname, string Given)>> Readings, Func<string, string, string> Join, string Source,
    Func<IEnumerable<string>> Lines, int Population, Func<int, string> GivenTable)
{
    private readonly Lazy<NameTables> tables = new(() => NameTables.Parse(Lines()));

    public NameTables Tables => tables.Value;
}

/// <summary>
/// Name tables of one country, each row kind TAB gender (M, F; empty for surnames) TAB name TAB holders. Kinds: SURNAME,
/// FULL, and the given-name kinds a profile names. Keys fold as the name comparison does (<see cref="NameComparison.NameKey"/>);
/// forms that fold to one key are one name and their holders add up. A name outside a table counts as its fewest holders
/// (the published top-100 tables' 100th row); a table's size is its number of published rows.
/// </summary>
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

    /// <summary>The comparison key a table row and a looked-up name share.</summary>
    public static string Key(string name) => NameComparison.NameKey(name, foldVariants: true);

    /// <summary>The holders of a name, or the table's fewest when it is outside; with the table's size, for the words.</summary>
    public (int Holders, bool Listed, int TableRows) Holders(string kind, char gender, string key)
    {
        var (fewest, rows) = bound[(kind, gender)];
        return table.TryGetValue((kind, gender, key), out var n) ? (n, true, rows) : (fewest, false, rows);
    }

    public bool Contains(string kind, char gender, string key) => table.ContainsKey((kind, gender, key));
}

/// <summary>The countries whose name statistics the system holds.</summary>
public static class NameFrequencyProfiles
{
    private const int LongestSurname = 2;

    /// <summary>
    /// 內政部戶政司《全國姓名統計分析》(2023-10, reference date 2023-06-30): every Han name of Taiwan's household registration.
    /// A name qualifies when it is contiguous Han ideographs only, as written: any space, separator, punctuation, mask,
    /// symbol or other script disqualifies it, and it names somebody (not 王某某) with a key left to compare. Two names agree
    /// when their variant-folded keys are equal in order (no surname moved to either end). Readings are exhaustive: a surname
    /// of one or two characters starting at any position, the given part every character after it (at least one), so a
    /// married name with one or more surnames in front (阮陳淑芬, 歐陽陳怡君, 阮歐陽淑芬) is read at its own surname too. The
    /// surname comes first. A one-character given part is in SINGLE, a longer one in GIVEN (whose rows are all two
    /// characters, so a longer one counts as its bound).
    /// </summary>
    public static readonly NameFrequencyProfile Taiwan = new("TW",
        Qualifies: n => NameComparison.IsName(n) && n.Trim().EnumerateRunes().All(CjkText.IsHanIdeograph) && NativeNames.IsComplete(n) && NameTables.Key(n).Length > 0,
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
