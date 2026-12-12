using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>
/// Taiwan's published name statistics and the estimate read from them (identity-adjudication.md#direct-name-and-birth-match);
/// the judgement of an estimate is tested in Unit/IdentityAdjudication/NamesakeJudgementTests. Given name 彥澄 is invented.
/// </summary>
[Unit(typeof(NameFrequency), typeof(NameTables))]
public class NameFrequencyTests
{
    private static readonly NameFrequencyProfile Taiwan = NameFrequencyProfiles.Taiwan;

    // The dependence factor scales the namesakes alone; these tests read the holders and whether there is an estimate.
    private const double DependenceFactor = 5;

    [Fact]
    public void Variant_and_simplified_forms_fold_to_the_table_key() =>
        Assert.Equal(1_239_880, NameFrequency.Estimate("张文华", Gender.Male, Taiwan, DependenceFactor)!.SurnameHolders);

    [Fact]
    public void Rows_that_fold_to_one_key_add_up() =>
        Assert.Equal((30, true, 2), NameTables.Parse(["SURNAME\t\t鍾\t10", "SURNAME\t\t鐘\t20"]).Holders(NameTables.Surname, NameTables.NoGender, NameTables.Key("钟")));

    [Theory]
    [InlineData("阮", Gender.Male)]
    [InlineData("阮彥澄", null)]
    public void Under_two_characters_or_no_gender_cannot_be_estimated(string name, Gender? gender) =>
        Assert.Null(NameFrequency.Estimate(name, gender, Taiwan, DependenceFactor));

    [Theory]
    [InlineData("阮彥澄", true)]
    [InlineData("𠀋彥澄", true)]        // an ideograph outside the basic block
    [InlineData("怡君 陳", false)]       // a space inside: not written as one name
    [InlineData("阮彥　澄", false)]      // a full-width space
    [InlineData("阮・彥澄", false)]      // a separator
    [InlineData("阮○澄", false)]        // a mask
    [InlineData("䷀䷁", false)]          // Yijing hexagrams only: a symbol block beside the ideographs, nothing left to compare
    [InlineData("阮䷀澄", false)]        // a hexagram between ideographs
    [InlineData("㐀彥澄", true)]        // an ideograph of Extension A
    [InlineData("﨑彥澄", true)]         // a compatibility ideograph NFKC leaves as it is (U+FA11)
    [InlineData("﨎彥澄", true)]         // another (U+FA0E)
    [InlineData("王某某", false)]        // names nobody
    [InlineData("Juan Yen-Cheng", false)]
    public void A_Taiwan_name_qualifies_only_as_contiguous_Han_characters(string name, bool qualifies) =>
        Assert.Equal(qualifies, Taiwan.Qualifies(name));

    [Theory]
    [InlineData("阮彥澄", "阮彦澄", true)]   // a variant character folds
    [InlineData("華阮彥", "阮彥華", false)]  // the same characters in another order are another name
    public void Two_Taiwan_names_agree_on_equal_keys_in_order(string a, string b, bool agree) =>
        Assert.Equal(agree, Taiwan.Agree(a, b));

    [Fact]
    public void Taiwan_readings_are_every_one_or_two_character_surname_with_the_rest_as_given_part() =>
        Assert.Equal([("歐", "陽陳怡君"), ("歐陽", "陳怡君"), ("陽", "陳怡君"), ("陽陳", "怡君"), ("陳", "怡君"), ("陳怡", "君"), ("怡", "君")],
            Taiwan.Readings("歐陽陳怡君"));
}
