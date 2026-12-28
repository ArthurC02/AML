using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(NameFrequencyProfile), typeof(NameTables))]
public class NameFrequencyTests
{
    private static readonly NameFrequencyProfile Taiwan = NameFrequencyProfiles.Taiwan;

    private const double DependenceFactor = 5;

    [Fact]
    public void Variant_and_simplified_forms_fold_to_the_table_key() =>
        Assert.Equal(1_239_880, Taiwan.Estimate("张文华", Gender.Male, DependenceFactor)!.SurnameHolders);

    [Fact]
    public void A_reading_written_in_simplified_characters_is_looked_up_by_its_folded_key()
    {
        var unfolded = Taiwan with { Readings = _ => [("钟", "志伟")] };
        var folded = Taiwan.Estimate("鐘志偉", Gender.Male, DependenceFactor)!;
        Assert.True(folded is { SurnameListed: true, GivenListed: true });
        Assert.Equal(folded with { Surname = "钟", Given = "志伟" }, unfolded.Estimate("钟志伟", Gender.Male, DependenceFactor));
    }

    [Fact]
    public void Rows_that_fold_to_one_key_add_up() =>
        Assert.Equal((30, true, 2), NameTables.Parse(["SURNAME\t\t鍾\t10", "SURNAME\t\t鐘\t20"]).Holders(NameTable.Surname, gender: null, "鐘"));

    [Theory]
    [InlineData("阮", Gender.Male)]
    [InlineData("阮彥澄", null)]
    public void Under_two_characters_or_no_gender_cannot_be_estimated(string name, Gender? gender) =>
        Assert.Null(Taiwan.Estimate(name, gender, DependenceFactor));

    [Theory]
    [InlineData("阮彥澄", true)]
    [InlineData("𠀋彥澄", true)]
    [InlineData("怡君 陳", false)]
    [InlineData("阮彥　澄", false)]
    [InlineData("阮・彥澄", false)]
    [InlineData("阮○澄", false)]
    [InlineData("䷀䷁", false)]
    [InlineData("阮䷀澄", false)]
    [InlineData("㐀彥澄", true)]
    [InlineData("﨑彥澄", true)]
    [InlineData("﨎彥澄", true)]
    [InlineData("王某某", false)]
    [InlineData("Juan Yen-Cheng", false)]
    public void A_Taiwan_name_qualifies_only_as_contiguous_Han_characters(string name, bool qualifies) =>
        Assert.Equal(qualifies, Taiwan.Qualifies(name));

    [Theory]
    [InlineData("阮彥澄", "阮彦澄", true)]
    [InlineData("華阮彥", "阮彥華", false)]
    public void Two_Taiwan_names_agree_on_equal_keys_in_order(string a, string b, bool agree) =>
        Assert.Equal(agree, Taiwan.Agree(a, b));

    [Fact]
    public void Taiwan_readings_are_every_one_or_two_character_surname_with_the_rest_as_given_part() =>
        Assert.Equal([("歐", "陽陳怡君"), ("歐陽", "陳怡君"), ("陽", "陳怡君"), ("陽陳", "怡君"), ("陳", "怡君"), ("陳怡", "君"), ("怡", "君")],
            Taiwan.Readings("歐陽陳怡君"));
}
