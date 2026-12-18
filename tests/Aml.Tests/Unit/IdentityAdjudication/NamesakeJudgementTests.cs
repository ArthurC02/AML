using System.Globalization;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The common-name judgement (identity-adjudication.md#direct-name-and-birth-match): 5 × surname holders × given-name holders
/// / 23,373,283, common above 100; a name outside a table counts as its 100th row. Expected values from that formula and
/// the published tables. Given names 彥澄 and 澄 and the surname 甯 are invented and absent from the tables.
/// </summary>
[Unit(typeof(NameFrequencyPolicy))]
public class NamesakeJudgementTests
{
    private static readonly NameFrequencyCountry Taiwan = NameFrequencyPolicy.Default.For("TW")!;

    [Fact]
    public void Taiwan_is_the_only_country_with_statistics_at_its_default_numbers()
    {
        Assert.Equal(["TW"], NameFrequencyPolicy.Default.Countries.Select(c => c.Profile.Country));
        Assert.Equal((23_373_283, 5.0, 100), (Taiwan.Profile.Population, Taiwan.Settings.DependenceFactor, Taiwan.Settings.MaxNamesakes));
        Assert.Null(NameFrequencyPolicy.Default.For("JP"));
        Assert.Same(Taiwan.Profile, NameFrequencyPolicy.Default.For("tw")!.Profile); // a country code in any case
    }

    [Fact]
    public void The_configured_numbers_change_the_estimate_and_its_limit()
    {
        var e = (Taiwan with { Settings = new(2, 40) }).Judge("阮彥澄", Gender.Male)!;
        Assert.Equal(("17.3", 40, false), (e.Estimate.Namesakes.ToString("0.0", CultureInfo.InvariantCulture), e.Limit, e.Common));
        Assert.Throws<ArgumentException>(() => NameFrequencyPolicy.Default.With("JP", new(5, 100)));
        Assert.Equal(40, NameFrequencyPolicy.Default.With("tw", new(5, 40)).For("TW")!.Settings.MaxNamesakes);
    }

    [Theory]
    [InlineData(5.0, 100, true)]
    [InlineData(1.0, 1, true)]
    [InlineData(1000.0, 1_000_000, true)]
    [InlineData(0.99, 100, false)]
    [InlineData(1000.01, 100, false)]
    [InlineData(5.0, 0, false)]
    [InlineData(5.0, 1_000_001, false)]
    [InlineData(double.NaN, 100, false)]
    [InlineData(double.PositiveInfinity, 100, false)]
    public void Settings_lie_in_their_ranges(double factor, int limit, bool valid) =>
        Assert.Equal(valid, new NameFrequencySettings(factor, limit).IsValid);

    [Theory]
    [InlineData("張文華", Gender.Male, "張", "文華", 1_239_880, true, 4_305, true, "1141.8", true)]
    [InlineData("阮彥澄", Gender.Male, "阮", "彥澄", 49_289, true, 4_094, false, "43.2", false)]
    [InlineData("阮彥澄", Gender.Female, "阮", "彥澄", 49_289, true, 8_002, false, "84.4", false)]
    // A given part of three characters is looked up in the given-name table and, outside it, counts as its 100th row.
    [InlineData("阮彥澄華", Gender.Male, "阮", "彥澄華", 49_289, true, 4_094, false, "43.2", false)]
    [InlineData("阮彥澄華", Gender.Female, "阮", "彥澄華", 49_289, true, 8_002, false, "84.4", false)]
    [InlineData("戴彥澄", Gender.Male, "戴", "彥澄", 82_124, true, 4_094, false, "71.9", false)]
    [InlineData("戴彥澄", Gender.Female, "戴", "彥澄", 82_124, true, 8_002, false, "140.6", true)]
    [InlineData("沈彥澄", Gender.Male, "沈", "彥澄", 120_364, true, 4_094, false, "105.4", true)]
    [InlineData("盧彥澄", Gender.Male, "盧", "彥澄", 111_185, true, 4_094, false, "97.4", false)]
    [InlineData("甯家豪", Gender.Male, "甯", "家豪", 15_329, false, 14_038, true, "46.0", false)]
    [InlineData("陳澄", Gender.Male, "陳", "澄", 2_618_994, true, 324, false, "181.5", true)]
    // A compound surname: the reading 歐陽 + 淑芬 decides (陽 + 淑芬 gives the same; the first found is shown).
    [InlineData("歐陽淑芬", Gender.Female, "歐陽", "淑芬", 15_329, false, 31_879, true, "104.5", true)]
    // Three readings: 范 + 姜家豪 69.4, 范姜 + 家豪 46.0, 姜 + 家豪 (a married name) 102.4 decides.
    [InlineData("范姜家豪", Gender.Male, "姜", "家豪", 34_083, true, 14_038, true, "102.4", true)]
    // Two table rows folding to one key add up: 鍾 152,552 + 鐘 28,759.
    [InlineData("鍾彥澄", Gender.Male, "鐘", "彥澄", 181_311, true, 4_094, false, "158.8", true)]
    // What is shown is what is compared: 100.0032 shows and compares as 100.0, not above the limit; 100.106 as 100.1, above it.
    [InlineData("杜承恩", Gender.Male, "杜", "承恩", 54_163, true, 8_631, true, "100.0", false)]
    [InlineData("傅志成", Gender.Male, "傅", "志成", 52_562, true, 8_903, true, "100.1", true)]
    // A compound surname after a married surname: the reading 歐陽 + 淑芬 (104.5) is found at the second position.
    [InlineData("阮歐陽淑芬", Gender.Female, "歐陽", "淑芬", 15_329, false, 31_879, true, "104.5", true)]
    // The known cost: a common surname second to last is read as a married name's own surname (林＋澄), and refused.
    [InlineData("阮林澄", Gender.Female, "林", "澄", 1_947_520, true, 824, false, "343.3", true)]
    public void The_estimate_is_the_largest_over_the_readings(string name, Gender gender, string surnamePart, string givenPart, int surname, bool surnameListed,
        int given, bool givenListed, string namesakes, bool common)
    {
        var j = Taiwan.Judge(name, gender)!;
        var e = j.Estimate;
        Assert.Equal((surnamePart, givenPart, surname, surnameListed, given, givenListed, (string?)null, namesakes, common),
            (e.Surname, e.Given, e.SurnameHolders, e.SurnameListed, e.GivenHolders, e.GivenListed, e.FullTableName, e.Namesakes.ToString("0.0", CultureInfo.InvariantCulture), j.Common));
    }

    [Theory]
    [InlineData("陳冠宇", Gender.Male, "陳冠宇")]    // the first row of the male full-name table
    [InlineData("陳怡君", Gender.Female, "陳怡君")]
    [InlineData("阮陳淑芬", Gender.Female, "陳淑芬")]  // a married name: the tail 陳淑芬 is in the female full-name table
    // Married names with a compound surname, read at every position: the maiden full name is found wherever it starts.
    [InlineData("歐陽陳怡君", Gender.Female, "陳怡君")]
    [InlineData("歐陽陳淑芬", Gender.Female, "陳淑芬")]
    [InlineData("司徒陳怡君", Gender.Female, "陳怡君")]
    public void A_name_or_a_reading_in_the_full_name_table_is_common_whatever_the_estimate(string name, Gender gender, string found)
    {
        var j = Taiwan.Judge(name, gender)!;
        var e = j.Estimate;
        Assert.Equal((found, true), (e.FullTableName, j.Common));
        Assert.Equal($"全名「{found}」在同性別常見姓名表內", j.Detail());
    }

    [Fact]
    public void The_detail_names_the_reading_and_the_numbers_used() =>
        Assert.Equal("讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 8,002 人計），估計同名同姓 84.4 人，上限 100", Taiwan.Judge("阮彥澄", Gender.Female)!.Detail());
}
