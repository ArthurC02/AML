using Aml.Core.PublicTextReading.Ages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(StatedAges))]
public class StatedAgesTests
{
    private static IEnumerable<StatedAge> OfTheName(string text, params string[] names) => StatedAges.Read(text, names).Ages.Where(a => a.Upper is null);

    [Theory]
    [InlineData("張文華今年四十五歲", 45)]
    [InlineData("廿二歲的張文華", 22)]
    [InlineData("張文華（45足歲）", 45)]
    [InlineData("張文華（男，45歲）", 45)]
    [InlineData("張文華（女、四十五歲）", 45)]
    [InlineData("張文華現年45周歲", 45)]
    [InlineData("Chang Wen-Hua, aged 45, was indicted", 45)]
    [InlineData("the 45-year-old Chang Wen-Hua", 45)]
    [InlineData("Chang Wen-Hua, 45 years old, was indicted", 45)]
    [InlineData("张文华（45岁）涉嫌诈骗", 45)]
    [InlineData("張文華（1歲）", 1)]
    [InlineData("張文華（120歲）", 120)]
    [InlineData("張文華（４５歲）", 45)]
    public void Stated_ages_in_every_counted_form(string text, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, ["張文華", "张文华", "Chang Wen-Hua"]));

    [Theory]
    [InlineData("\U0000F9E1小四（45歲）涉嫌詐欺", "李小四", 45)]
    [InlineData("李小四（45歲）涉嫌詐欺", "\U0000F9E1小四", 45)]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ－ｈｕａ, aged 45, was indicted", "Chang Wen－hua", 45)]
    [InlineData("Chang Wen－hua, aged 45, was indicted", "Ｃｈａｎｇ Ｗｅｎ－ｈｕａ", 45)]
    public void Stated_ages_are_read_whichever_side_is_folded(string text, string name, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, [name]));

    [Theory]
    [InlineData("被告張文華(1)涉嫌詐欺遭起訴。")]
    [InlineData("Chang Wen-Hua (45) was indicted")]
    [InlineData("張文華（0歲）涉嫌詐欺")]
    [InlineData("張文華（121歲）涉嫌詐欺")]
    [InlineData("王大同、張文華分別為44、45")]
    [InlineData("張文華（3٥歲）")]
    [InlineData("張文華（٥3歲）")]
    [InlineData("٥3歲的張文華遭起訴")]
    public void Numbers_that_are_not_ages_are_no_stated_age(string text)
    {
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華", "Chang Wen-Hua"]));
        Assert.Empty(OfTheName(text, "張文華", "Chang Wen-Hua"));
    }

    [Fact]
    public void A_digit_run_touching_a_supplementary_plane_digit_is_no_age() =>
        Assert.Empty(OfTheName("張文華（3𝟝歲）", "張文華"));

    [Theory]
    [InlineData("張文華七八十歲")]
    [InlineData("張文華20多歲")]
    [InlineData("未滿18歲的張文華")]
    [InlineData("被害人平均年齡65歲，張文華否認")]
    [InlineData("王大同、李四分別為44歲、45歲")]
    [InlineData("李小四（男，45歲）與張文華涉詐欺")]
    [InlineData("主嫌張文華與25歲的張文華明遭起訴")]
    [InlineData("25歲的張文華宏遭起訴")]
    [InlineData("張文華（٤٥歲）")]
    public void Approximations_thresholds_and_other_people_are_not_stated_ages(string text) =>
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華"]));

    [Theory]
    [InlineData("被告張文華，30歲的李四為其友人。")]
    [InlineData("張文華（25歲的兒子到場）")]
    [InlineData("張文華65歲以上")]
    [InlineData("張文華30歲至40歲")]
    [InlineData("不到30歲的張文華")]
    [InlineData("幾十歲的張文華")]
    [InlineData("張文華、李小明分別為44歲、2人")]
    [InlineData("張文華45歲到案說明。")]
    [InlineData("Chang Wen-hua, aged 45 at the time")]
    [InlineData("about 45-year-old Chang Wen-hua")]
    [InlineData("時年約 30 歲的張文華")]
    [InlineData("30-40-year-old Chang Wen-hua was indicted.")]
    [InlineData("王大同、張文華分別為44歲、45歲")]
    [InlineData("張文華、李小明分別為44、42歲")]
    [InlineData("一、25歲的張文華涉嫌詐欺。")]
    [InlineData("2.5歲的張文華")]
    public void Ages_of_another_noun_approximations_and_ranges_are_not_read(string text) =>
        Assert.Empty(OfTheName(text, "張文華", "李小明", "Chang Wen-hua"));

    [Theory]
    [InlineData("張文華，45歲。", "張文華", 45)]
    [InlineData("被告張文華，30歲的李四（男）為其友人。", "李四", 30)]
    [InlineData("Chang Wen-hua, aged 45.", "Chang Wen-hua", 45)]
    public void Plain_ages_are_still_read(string text, string name, int age) =>
        Assert.Equal([new StatedAge(age, false, false)], OfTheName(text, name));

    [Theory]
    [InlineData("被告張文華（30歲）", true)]
    [InlineData("歐陽張文華（30歲）", false)]
    public void An_age_after_a_name_not_whole_on_the_left_is_uncertain(string text, bool whole) =>
        Assert.Equal([new StatedAge(30, false, !whole)], OfTheName(text, "張文華"));

    [Fact]
    public void Two_ages_around_one_mention_are_both_read() =>
        Assert.Equal([new StatedAge(45, false, false), new StatedAge(30, false, false)], OfTheName("30歲的張文華（45歲）。", "張文華"));

    [Theory]
    [InlineData("45歲的張文華表示不知情", "45?", null)]
    [InlineData("25歲的張文華𡘙遭起訴", "25?", null)]
    [InlineData("25歲的張文華VS明。", "25?", null)]
    [InlineData("25歲的張文華ZWJ明。", "25?", null)]
    [InlineData("25-year-old 張文華明。", "25?", null)]
    [InlineData("25歲的張文華PRIVATE遭起訴", "25?", null)]
    [InlineData("25歲的張文華明。張文華（30歲）。", "25?,30", 30)]
    [InlineData("主嫌張文華與張文華明遭起訴。張文華（60歲）稱不知情。", "60", 60)]
    [InlineData("張文華（60歲）稱不知情。張文華（45歲）否認。", "60,45", null)]
    public void Every_age_is_read_and_one_before_a_name_that_is_not_whole_is_uncertain(string text, string ages, int? documentAge)
    {
        text = text.Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal).Replace("ZWJ", char.ConvertFromUtf32(0x200D), StringComparison.Ordinal);
        text = text.Replace("PRIVATE", "", StringComparison.Ordinal);
        Assert.Equal(ages, string.Join(",", OfTheName(text, "張文華").Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));
        Assert.Equal(documentAge, StatedAges.FindStatedAge(text, ["張文華"]));
    }

    [Theory]
    [InlineData("25-year-old Chang Wen-Huason was indicted.", "")]
    [InlineData("25-year-old Chang Wen-Hua was indicted.", "25")]
    [InlineData("25-year-old Chang Wen-Hua-Lin was indicted.", "25?")]
    public void The_english_age_before_a_name_is_read_only_beside_a_mention(string text, string ages) =>
        Assert.Equal(ages, string.Join(",", OfTheName(text, "Chang Wen-Hua").Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));

    [Theory]
    [InlineData("張文１")]
    [InlineData("張文1")]
    public void A_name_is_searched_with_its_digits_in_the_texts_width(string name) =>
        Assert.Equal(30, StatedAges.FindStatedAge("張文１（30歲）。", [name]));

    [Fact]
    public void Stated_age_of_someone_else_or_in_another_sentence_is_ignored()
    {
        Assert.Null(StatedAges.FindStatedAge("王姓男子（52歲）與張文華合作", ["張文華"]));
        Assert.Null(StatedAges.FindStatedAge("張文華遭起訴。另一名被告45歲。", ["張文華"]));
    }
}
