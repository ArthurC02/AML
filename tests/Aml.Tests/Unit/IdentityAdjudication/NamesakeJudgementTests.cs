using System.Globalization;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NameFrequencyPolicy))]
public class NamesakeJudgementTests
{
    private static readonly NameFrequencyCountry Taiwan = NameFrequencyPolicy.Default.For(CountryCode.Taiwan)!;
    private static readonly CountryCode Japan = CountryCode.Of("JP")!;

    [Fact]
    public void Taiwan_is_the_only_country_with_statistics_at_its_default_numbers()
    {
        Assert.Equal([CountryCode.Taiwan], NameFrequencyPolicy.Default.Countries.Select(c => c.Profile.Country));
        Assert.Equal((23_373_283, 5.0, 100), (Taiwan.Profile.Population, Taiwan.Settings.DependenceFactor, Taiwan.Settings.MaxNamesakes));
        Assert.Null(NameFrequencyPolicy.Default.For(Japan));
    }

    [Fact]
    public void The_configured_numbers_change_the_estimate_and_its_limit()
    {
        var e = (Taiwan with { Settings = new(2, 40) }).Judge("阮彥澄", Gender.Male)!;
        Assert.Equal(("17.3", 40, false), (e.Estimate.Namesakes.ToString("0.0", CultureInfo.InvariantCulture), e.Limit, e.Common));
        Assert.Throws<ArgumentException>(() => NameFrequencyPolicy.Default.With(Japan, new(5, 100)));
        Assert.Equal(40, NameFrequencyPolicy.Default.With(CountryCode.Taiwan, new(5, 40)).For(CountryCode.Taiwan)!.Settings.MaxNamesakes);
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
    [InlineData("阮彥澄華", Gender.Male, "阮", "彥澄華", 49_289, true, 4_094, false, "43.2", false)]
    [InlineData("甯家豪", Gender.Male, "甯", "家豪", 15_329, false, 14_038, true, "46.0", false)]
    [InlineData("陳澄", Gender.Male, "陳", "澄", 2_618_994, true, 324, false, "181.5", true)]
    [InlineData("歐陽淑芬", Gender.Female, "歐陽", "淑芬", 15_329, false, 31_879, true, "104.5", true)]
    [InlineData("范姜家豪", Gender.Male, "姜", "家豪", 34_083, true, 14_038, true, "102.4", true)]
    [InlineData("鍾彥澄", Gender.Male, "鐘", "彥澄", 181_311, true, 4_094, false, "158.8", true)]
    [InlineData("杜承恩", Gender.Male, "杜", "承恩", 54_163, true, 8_631, true, "100.0", false)]
    [InlineData("傅志成", Gender.Male, "傅", "志成", 52_562, true, 8_903, true, "100.1", true)]
    [InlineData("阮歐陽淑芬", Gender.Female, "歐陽", "淑芬", 15_329, false, 31_879, true, "104.5", true)]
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
    [InlineData("陳冠宇", Gender.Male, "陳冠宇")]
    [InlineData("陳怡君", Gender.Female, "陳怡君")]
    [InlineData("阮陳淑芬", Gender.Female, "陳淑芬")]
    [InlineData("歐陽陳怡君", Gender.Female, "陳怡君")]
    public void A_name_or_a_reading_in_the_full_name_table_is_common_whatever_the_estimate(string name, Gender gender, string found)
    {
        var j = Taiwan.Judge(name, gender)!;
        var e = j.Estimate;
        Assert.Equal((found, true), (e.FullTableName, j.Common));
        Assert.Equal($"全名「{found}」在同性別常見姓名表內", j.Note());
    }

    [Fact]
    public void The_note_names_the_reading_and_the_numbers_used() =>
        Assert.Equal("讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 8,002 人計），估計同名同姓 84.4 人，上限 100", Taiwan.Judge("阮彥澄", Gender.Female)!.Note());
}
