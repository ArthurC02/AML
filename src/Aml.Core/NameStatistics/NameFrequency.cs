using System.Globalization;
using Aml.Core.Shared;

namespace Aml.Core.NameStatistics;

/// <summary>How many people an estimate says share one full name, or that it is common, with the reading that decided.
/// Surname and given names outside the published tables count as the table's last row.</summary>
/// <param name="Surname">The deciding reading's surname part.</param>
/// <param name="Given">The deciding reading's given part.</param>
/// <param name="SurnameHolders">Holders of the surname, or the table's bound when it is outside the table.</param>
/// <param name="SurnameTableRows">The surname table's size (its published rows), named when the surname is outside it.</param>
/// <param name="GivenHolders">Holders of the given name for the gender, or the table's bound when it is outside the table.</param>
/// <param name="GivenTableRows">The given-name table's size for the gender, named when the given name is outside it.</param>
/// <param name="FullTableName">The whole name, or a reading's full name, found in the gender's full-name table: common whatever the estimate.</param>
/// <param name="Namesakes">The estimate, rounded to one decimal: the number shown is the number compared.</param>
/// <param name="Limit">The whole number above which the name is common.</param>
public sealed record NameEstimate(string Surname, string Given, int SurnameHolders, bool SurnameListed, int SurnameTableRows, int GivenHolders, bool GivenListed,
    int GivenTableRows, string? FullTableName, double Namesakes, int Limit)
{
    public bool Common => FullTableName is not null || Namesakes > Limit;

    /// <summary>The numbers used, in words: 讀法 張＋文華：姓氏 1,239,880 人，名字 4,305 人，估計同名同姓 1,141.8 人，上限 100.</summary>
    public string Detail() => FullTableName is { } full
        ? $"全名「{full}」在同性別常見姓名表內"
        : string.Create(CultureInfo.InvariantCulture,
            $"讀法 {Surname}＋{Given}：姓氏{Holders(SurnameHolders, SurnameListed, SurnameTableRows)}，名字{Holders(GivenHolders, GivenListed, GivenTableRows)}，估計同名同姓 {Namesakes:N1} 人，上限 {Limit:N0}");

    private static string Holders(int n, bool listed, int rows)
    {
        var count = n.ToString("N0", CultureInfo.InvariantCulture);
        return listed ? $" {count} 人" : string.Create(CultureInfo.InvariantCulture, $"在前 {rows:N0} 名外（以 {count} 人計）");
    }
}

/// <summary>
/// The common-name estimate, the same arithmetic for every country: DependenceFactor × surname holders × given-name holders
/// / population for every reading the country's profile gives, rounded to one decimal, the largest deciding; common above
/// MaxNamesakes, or when the whole name or a reading's full name (joined in the profile's order) is in the full-name table.
/// </summary>
public static class NameFrequency
{
    private const int ShownDecimals = 1;

    /// <summary>Null when the estimate cannot be made (the name has no reading, or no gender), which is common.</summary>
    public static NameEstimate? Estimate(string name, Gender? gender, NameFrequencyCountry country)
    {
        var (profile, settings) = (country.Profile, country.Settings);
        if (gender is not ({ } g and (Gender.Male or Gender.Female))) return null;
        var readings = profile.Readings(name);
        if (readings.Count == 0) return null;
        var sex = g == Gender.Male ? 'M' : 'F';
        var t = profile.Tables;
        var full = new[] { NameTables.Key(name) }.Concat(readings.Select(r => NameTables.Key(profile.Join(r.Surname, r.Given))))
            .FirstOrDefault(k => t.Contains(NameTables.Full, sex, k));
        return readings.Select(r =>
        {
            var (surnameKey, givenKey) = (NameTables.Key(r.Surname), NameTables.Key(r.Given));
            var (surname, surnameListed, surnameRows) = t.Holders(NameTables.Surname, NameTables.NoGender, surnameKey);
            var (given, givenListed, givenRows) = t.Holders(profile.GivenTable(givenKey.EnumerateRunes().Count()), sex, givenKey);
            var namesakes = Math.Round(settings.DependenceFactor * surname * given / profile.Population, ShownDecimals, MidpointRounding.AwayFromZero);
            return new NameEstimate(r.Surname, r.Given, surname, surnameListed, surnameRows, given, givenListed, givenRows, full, namesakes, settings.MaxNamesakes);
        }).MaxBy(e => e.Namesakes);
    }
}
