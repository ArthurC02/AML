using System.Globalization;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.NameStatistics;

/// <summary>Surname and given names outside the published tables count as the table's last row.</summary>
/// <param name="Namesakes">Rounded to one decimal: the number shown is the number compared.</param>
public sealed record NameEstimate(string Surname, string Given, int SurnameHolders, bool SurnameListed, int SurnameTableRows, int GivenHolders, bool GivenListed,
    int GivenTableRows, string? FullTableName, double Namesakes)
{
    public string Detail() => FullTableName is { } full
        ? $"全名「{full}」在同性別常見姓名表內"
        : string.Create(CultureInfo.InvariantCulture,
            $"讀法 {Surname}＋{Given}：姓氏{Holders(SurnameHolders, SurnameListed, SurnameTableRows)}，名字{Holders(GivenHolders, GivenListed, GivenTableRows)}，估計同名同姓 {Namesakes:N1} 人");

    private static string Holders(int n, bool listed, int rows)
    {
        var count = n.ToString("N0", CultureInfo.InvariantCulture);
        return listed ? $" {count} 人" : string.Create(CultureInfo.InvariantCulture, $"在前 {rows:N0} 名外（以 {count} 人計）");
    }
}

/// <summary>The same arithmetic for every country (docs/feature/identity-adjudication.md#direct-name-and-birth-match).</summary>
public static class NameFrequency
{
    private const int ShownDecimals = 1;

    /// <summary>Null without a reading or a gender.</summary>
    /// <param name="dependenceFactor">How far surname and given name are not independent: a judgement number, the caller's.</param>
    public static NameEstimate? Estimate(string name, Gender? gender, NameFrequencyProfile profile, double dependenceFactor)
    {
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
            var namesakes = Math.Round(dependenceFactor * surname * given / profile.Population, ShownDecimals, MidpointRounding.AwayFromZero);
            return new NameEstimate(r.Surname, r.Given, surname, surnameListed, surnameRows, given, givenListed, givenRows, full, namesakes);
        }).MaxBy(e => e.Namesakes);
    }
}
