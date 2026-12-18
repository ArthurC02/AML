using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Ages stated next to a name in public text (extraction-and-normalization.md) on minimal synthetic data.</summary>
[Unit(typeof(StatedAges))]
public class StatedAgesTests
{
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
    [InlineData("張文華（４５歲）", 45)]                 // full-width digits read as their half-width value
    [InlineData("４５歲的張文華遭起訴", 45)]
    [InlineData("Chang Wen-Hua, aged ４５, was indicted", 45)]
    [InlineData("25歲的張文華遭起訴", 25)]              // the age before a whole mention
    [InlineData("25歲的張文華。", 25)]
    public void Stated_ages_in_every_counted_form(string text, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, ["張文華", "张文华", "Chang Wen-Hua"]));

    // The name and the text meet through the reading fold, whichever side is written full-width or with a compatibility
    // ideograph (李 U+F9E1 is the compatibility form of 李 U+674E).
    [Theory]
    [InlineData("\U0000F9E1小四（45歲）涉嫌詐欺", "李小四", 45)]
    [InlineData("李小四（45歲）涉嫌詐欺", "\U0000F9E1小四", 45)]
    [InlineData("\U0000F9E1小四（45歲）涉嫌詐欺", "\U0000F9E1小四", 45)]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ－ｈｕａ, aged 45, was indicted", "Chang Wen－hua", 45)]
    [InlineData("Chang Wen－hua, aged 45, was indicted", "Ｃｈａｎｇ Ｗｅｎ－ｈｕａ", 45)]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ－ｈｕａ, aged 45, was indicted", "Ｃｈａｎｇ Ｗｅｎ－ｈｕａ", 45)]
    public void Stated_ages_are_read_whichever_side_is_folded(string text, string name, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, [name]));

    [Theory]                                // an age needs its unit and lies from 1 to 120; anything else is no age
    [InlineData("被告張文華(1)涉嫌詐欺遭起訴。")]  // a bare number after a name: a count or a note, not an age
    [InlineData("被告張文華(0)涉嫌詐欺遭起訴。")]
    [InlineData("被告張文華(999)涉嫌詐欺遭起訴。")]
    [InlineData("Chang Wen-Hua (45) was indicted")]
    [InlineData("張文華（0歲）涉嫌詐欺")]           // below 1
    [InlineData("張文華（121歲）涉嫌詐欺")]         // above 120
    [InlineData("張文華（200歲）涉嫌詐欺")]
    [InlineData("張文華（999歲）涉嫌詐欺")]
    [InlineData("王大同、張文華分別為44、45")]       // a respectively list without a unit
    // A run of ASCII digits touching a digit of another script is one mixed number, no age (U+0665 here).
    [InlineData("王大同、張文華分別為44歲、3٥歲。")]
    [InlineData("張文華（3٥歲）")]
    [InlineData("張文華（٥3歲）")]
    [InlineData("٥3歲的張文華遭起訴")]
    [InlineData("Chang Wen-Hua, aged 3٥, was indicted")]
    [InlineData("the ٥3-year-old Chang Wen-Hua")]
    public void Numbers_that_are_not_ages_are_no_stated_age(string text)
    {
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華", "Chang Wen-Hua"]));
        Assert.Empty(StatedAges.FindAll(text, ["張文華", "Chang Wen-Hua"]));
    }

    // Supplementary-plane digits (𝟝 U+1D7DD) are digits too (both sides: TextCleaningTests.Touching_a_decimal_digit).
    [Fact]
    public void A_digit_run_touching_a_supplementary_plane_digit_is_no_age() =>
        Assert.Empty(StatedAges.FindAll("張文華（3𝟝歲）", ["張文華"]));

    [Theory]
    [InlineData("張文華七八十歲")]           // approximation
    [InlineData("張文華20多歲")]             // range
    [InlineData("未滿18歲的張文華")]          // threshold
    [InlineData("被害人平均年齡65歲，張文華否認")] // statistic, not adjacent
    [InlineData("王大同、李四分別為44歲、45歲")]  // the Profile person is not among them
    [InlineData("李小四（男，45歲）與張文華涉詐欺")] // another person's bracket
    [InlineData("主嫌張文華與25歲的張文華明遭起訴")]   // the age stands before a longer name, another person's
    [InlineData("25歲的張文華宏遭起訴")]
    [InlineData("張文華（٤٥歲）")]                    // digits of another script are no age
    public void Approximations_thresholds_and_other_people_are_not_stated_ages(string text) =>
        Assert.Null(StatedAges.FindStatedAge(text, ["張文華"]));

    // An age followed by 的 is the noun's after it; an approximation, threshold or range is no stated age (identity-rules.md
    // #age-stated-in-a-source).
    [Theory]
    [InlineData("被告張文華，30歲的李四為其友人。")]
    [InlineData("張文華（25歲的兒子到場）")]
    [InlineData("張文華（40歲左右）")]
    [InlineData("張文華40歲上下")]
    [InlineData("張文華65歲以上")]
    [InlineData("張文華18歲以下")]
    [InlineData("張文華30歲出頭")]
    [InlineData("張文華40歲許")]
    [InlineData("張文華30歲至40歲")]
    [InlineData("張文華30歲到40歲")]
    [InlineData("不到30歲的張文華")]
    [InlineData("不足18歲的張文華")]
    [InlineData("至少40歲的張文華")]
    [InlineData("高達70歲的張文華")]
    [InlineData("30至40歲的張文華")]
    [InlineData("30到40歲的張文華")]
    [InlineData("30～40歲的張文華")]
    [InlineData("30-40歲的張文華")]
    [InlineData("三、四十歲的張文華")]
    [InlineData("幾十歲的張文華")]
    [InlineData("張文華、李小明分別為44歲、2人")]   // a bare number after an age
    [InlineData("Chang Wen-hua, aged 3 months, was found")]
    [InlineData("Chang Wen-hua, aged 18 to 25, was found")]
    [InlineData("張文華45歲至50")]
    // No closed form: no terminator after the unit, or no clause start before the number.
    [InlineData("張文華45歲到案說明。")]
    [InlineData("張文華，45歲－退休教師。")]
    [InlineData("Chang Wen-hua, aged 45 - a retired teacher")]
    [InlineData("張文華，3歲女兒走失。")]
    [InlineData("張文華，45歲前後。")]
    [InlineData("快45歲的張文華")]
    [InlineData("平均45歲的張文華")]
    [InlineData("45歲或50歲的張文華")]
    [InlineData("警方找不到25歲的張文華")]
    [InlineData("Chang Wen-hua, aged 45 at the time")]
    [InlineData("about 45-year-old Chang Wen-hua")]
    [InlineData("張文華，二十五六歲。")]
    [InlineData("30歲至40歲的張文華")]
    [InlineData("30歲到40歲的張文華")]
    [InlineData("30歲～40歲的張文華")]
    [InlineData("30歲-40歲的張文華")]
    [InlineData("不到 30 歲的張文華")]
    [InlineData("約 30 歲的張文華")]
    [InlineData("未滿 18 歲的張文華")]
    [InlineData("時年約 30 歲的張文華")]
    [InlineData("時年不到 30 歲的張文華")]
    [InlineData("王大同、張文華分別為44歲、30歲至40歲。")]
    [InlineData("王大同、張文華分別為44歲、30歲左右。")]
    [InlineData("王大同、張文華分別為44歲、30歲時涉案。")]
    [InlineData("王大同、張文華分別為44歲、30歲的兒子。")]
    [InlineData("30–40歲的張文華")]
    [InlineData("張文華30歲–40歲涉嫌詐欺")]
    [InlineData("30-40-year-old Chang Wen-hua was indicted.")]
    [InlineData("30 to 40-year-old Chang Wen-hua was indicted.")]
    [InlineData("張文華45歲到50歲")]
    [InlineData("張文華45歲～50")]
    [InlineData("Chang Wen-hua, aged 18-25, was found")]
    // 的 and a noun, or list numbering, before or after the age: no closed form; nor a number after a choice or list mark.
    [InlineData("王大同、張文華分別為44歲、45歲")]
    [InlineData("張文華與王大同分別44、45歲")]
    [InlineData("張文華、李小明分別為44、42歲")]
    [InlineData("據報張文華、王大同分別為30歲、40歲。")]
    [InlineData("主嫌張文華與25歲的張文華明遭起訴")]
    [InlineData("2.5歲的張文華")]
    [InlineData("2.5-year-old Chang Wen-hua")]
    [InlineData("30歲及40歲的張文華")]
    [InlineData("張文華，45歲的他涉嫌詐欺。")]
    [InlineData("張文華，45歲的被告否認。")]
    [InlineData("張文華，45歲的男子涉嫌詐欺。")]
    [InlineData("張文華，45歲的張男涉嫌詐欺。")]
    [InlineData("一、25歲的張文華涉嫌詐欺。")]
    [InlineData("1、25歲的張文華涉嫌詐欺。")]
    [InlineData("30、40歲的張文華涉嫌詐欺。")]
    [InlineData("30及40歲的張文華涉嫌詐欺。")]
    [InlineData("30/40歲的張文華涉嫌詐欺。")]
    [InlineData("30〜40歲的張文華涉嫌詐欺。")]
    [InlineData("Chang Wen-hua, aged 3.5 months, was found.")]
    [InlineData("Chang Wen-hua, aged 3٥, was found.")]
    public void Ages_of_another_noun_approximations_and_ranges_are_not_read(string text) =>
        Assert.Empty(StatedAges.FindAll(text, ["張文華", "李小明", "Chang Wen-hua"]));

    [Theory]
    [InlineData("張文華，45歲。", "張文華", "45")]
    [InlineData("張文華，45歲，涉嫌詐欺", "張文華", "45")]
    [InlineData("張文華（45歲）", "張文華", "45")]
    [InlineData("45歲的張文華", "張文華", "45")]
    [InlineData("被告張文華，30歲的李四為其友人。", "李四", "30")]
    [InlineData("Chang Wen-hua, aged 45, was found", "Chang Wen-hua", "45")]
    [InlineData("Chang Wen-hua, aged 45.", "Chang Wen-hua", "45")]
    [InlineData("張文華45歲時因詐欺被捕", "張文華", "45@event")]   // 歲時: the age at the event, as 時年
    public void Plain_ages_are_still_read(string text, string name, string ages) =>
        Assert.Equal(ages, string.Join(",", StatedAges.FindAll(text, [name]).Select(a => $"{a.Age}{(a.StatedAtEventTime ? "@event" : "")}")));

    [Theory]
    [InlineData("張文華", 3, true)]            // the end of the text
    [InlineData("25歲的張文華遭起訴", 7, true)]  // a particle that never starts a name
    [InlineData("25歲的張文華，", 7, true)]
    [InlineData("25歲的張文華明遭起訴", 7, false)] // a longer name
    public void A_whole_mention_ends_at_punctuation_the_end_or_a_safe_follower(string text, int end, bool whole) =>
        Assert.Equal(whole, WholeMentions.IsWholeOnRight(text, end));

    // On the left: the start, punctuation, a role word or a safe preceder; another ideograph may begin a longer name.
    // Text with the name 張文華 at the marked place (SUP: a supplementary ideograph U+21619, VS: U+FE00) → whole on the left.
    [Theory]
    [InlineData("張文華（30歲）", true)]             // the start of the text
    [InlineData("報導，張文華（30歲）", true)]         // after punctuation
    [InlineData("被告張文華（30歲）", true)]           // after a role word
    [InlineData("主嫌張文華（30歲）", true)]
    [InlineData("與張文華（30歲）", true)]             // after a safe preceder
    [InlineData("據報張文華（30歲）", true)]
    [InlineData("A張文華（30歲）", true)]              // a Latin letter before an ideograph name
    [InlineData("歐陽張文華（30歲）", false)]          // another ideograph: may be a longer name
    [InlineData("SUP張文華（30歲）", false)]
    [InlineData("歐VS張文華（30歲）", false)]           // a variation selector is skipped: 歐 decides
    [InlineData("和張文華（30歲）", false)]            // 和 is also a surname: not a safe preceder
    public void A_whole_mention_starts_at_the_start_punctuation_a_role_word_or_a_safe_preceder(string text, bool whole)
    {
        text = text.Replace("SUP", char.ConvertFromUtf32(0x21619), StringComparison.Ordinal).Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal);
        Assert.Equal(whole, WholeMentions.IsWholeOnLeft(text, text.IndexOf("張文華", StringComparison.Ordinal)));
        Assert.Equal([(30, false, !whole)], StatedAges.FindAll(text, ["張文華"]));
    }

    // Two ages around one mention are both read.
    [Theory]
    [InlineData("30歲的張文華（45歲）。", "45,30")]
    [InlineData("45歲的張文華（30歲）。", "30,45")]
    public void Every_statement_and_both_sides_of_a_mention_are_read(string text, string ages) =>
        Assert.Equal(ages, string.Join(",", StatedAges.FindAll(text, ["張文華"]).Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));

    // Every age next to the name is read; one before a name that is not a whole mention is marked uncertain (?). The page
    // reader (FindStatedAge) shows an age only when exactly one distinct certain age is read.
    [Theory]
    [InlineData("45歲的張文華表示不知情", "45?", null)]
    [InlineData("25歲的張文華遭起訴", "25", 25)]
    [InlineData("張文華（45歲）表示", "45", 45)]
    [InlineData("25歲的張文華𡘙遭起訴", "25?", null)]        // a supplementary-plane ideograph after the name
    [InlineData("25歲的張文華𠮷涉案。", "25?", null)]
    [InlineData("25歲的張文華VS明。", "25?", null)]          // a variation selector (U+FE00, written in below) before 明 is skipped
    [InlineData("25歲的張文華ZWJ明。", "25?", null)]         // so is U+200D
    [InlineData("25-year-old 張文華明。", "25?", null)]        // the English age-before-name form, the same check
    [InlineData("25-year-old 張文華遭起訴。", "25", 25)]
    [InlineData("25歲的張文華PRIVATE遭起訴", "25?", null)]  // a private-use (造字) character, U+E000 written in below, after the name
    // Every age, in either order.
    [InlineData("25歲的張文華明。張文華（30歲）。", "25?,30", 30)]
    [InlineData("主嫌張文華與張文華明遭起訴。張文華（60歲）稱不知情。", "60", 60)]
    [InlineData("張文華（60歲）稱不知情。張文華（45歲）否認。", "60,45", null)] // two certain ages: the page shows none
    public void Every_age_is_read_and_one_before_a_name_that_is_not_whole_is_uncertain(string text, string ages, int? pageAge)
    {
        text = text.Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal).Replace("ZWJ", char.ConvertFromUtf32(0x200D), StringComparison.Ordinal);
        text = text.Replace("PRIVATE", "", StringComparison.Ordinal);
        Assert.Equal(ages, string.Join(",", StatedAges.FindAll(text, ["張文華"]).Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));
        Assert.Equal(pageAge, StatedAges.FindStatedAge(text, ["張文華"]));
    }

    [Theory]
    [InlineData("25-year-old Chang Wen-Huason was indicted.", true)] // a Latin name that continues
    [InlineData("25-year-old Chang Wen-Hua was indicted.", false)]
    public void The_english_age_before_a_name_is_uncertain_when_the_name_continues(string text, bool uncertain) =>
        Assert.Equal([(25, false, uncertain)], StatedAges.FindAll(text, ["Chang Wen-Hua"]));

    // A name is searched in the text's width: full-width digits are half-width on both sides, so 張文１ and 張文1 are one name.
    [Theory]
    [InlineData("張文１")]
    [InlineData("張文1")]
    public void A_name_is_searched_with_its_digits_in_the_texts_width(string name) =>
        Assert.Equal(30, StatedAges.FindStatedAge("張文１（30歲）。", [name]));

    [Theory]
    [InlineData("張文華（45歲）涉嫌詐欺", 45)]
    [InlineData("負責人張文華今年46歲。", 46)]
    [InlineData("47歲的張文華遭起訴", 47)]
    public void Stated_age_is_read_next_to_the_name(string text, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, ["張文華"]));

    [Fact]
    public void Stated_age_of_someone_else_or_in_another_sentence_is_ignored()
    {
        Assert.Null(StatedAges.FindStatedAge("王姓男子（52歲）與張文華合作", ["張文華"]));
        Assert.Null(StatedAges.FindStatedAge("張文華遭起訴。另一名被告45歲。", ["張文華"]));
    }

    // A full form names somebody. Anonymised forms (surname + 姓 + any noun, or surname + 男, 女, 嫌 …) and masked ones
    // (○, Ｏ, O, ＊, *, Ｘ, X, 某) are not; 姓 counts only right after the surname, so a 姓 elsewhere stays a name character.
    [Theory]
    [InlineData("張文華", true)]
    [InlineData("歐陽志明", true)]
    [InlineData("志明", false)]
    [InlineData("林姓男子", false)]
    [InlineData("王姓女子", false)]
    [InlineData("陳姓嫌犯", false)]
    [InlineData("張姓負責人", false)]
    [InlineData("林姓主嫌", false)]
    [InlineData("歐陽姓男子", false)]
    [InlineData("歐陽男", false)]
    [InlineData("歐陽○明", false)]
    [InlineData("歐陽Ｏ明", false)]
    [InlineData("歐陽O明", false)]
    [InlineData("歐陽＊明", false)]
    [InlineData("歐陽*明", false)]
    [InlineData("歐陽X明", false)]
    [InlineData("陳某某", false)]
    [InlineData("陳志姓", true)]
    [InlineData("林俊男", true)] // a real name ending in 男 is not an anonymised form
    [InlineData("王勝男", true)]
    [InlineData("Xavier Ono", true)]
    public void A_full_form_names_somebody(string name, bool full) => Assert.Equal(full, SearchedNameForms.IsFullForm(name));
}
