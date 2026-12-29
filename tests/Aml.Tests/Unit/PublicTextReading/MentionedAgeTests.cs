using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using static Aml.Tests.Unit.PublicTextReading.StatedAgeAsserts;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsStated), typeof(StatedAges))]
public class MentionedAgeTests
{
    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 - a retired teacher", "45?")]
    [InlineData("Chang Wen-hua", "Aged 45+, Chang Wen-hua was indicted.", "45?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 60, was arrested on 20 May 2026.", "60?,20?")]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua (60 years old) was indicted.", "60?")]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua, 60 y/o, was indicted.", "60?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age (2024.05.01) 60, was indicted.", "5?,1?,60?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 6 months ago: 60, was indicted.", "")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60 days, faced 5 counts.", "")]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged 45, and 60.", "45?,60?")]
    [InlineData("Ou Wen-hua|Ou", "45 through 60-year-old Ou Wen-hua was indicted.", "45?,60?")]
    [InlineData("To Wen-hua|To", "TO WEN-HUA, AGED UP TO 60, WAS INDICTED.", "")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged over 25, faces 50 counts.", "25?,50?")]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60 to 10 years in prison.", "60?,10?")]
    [InlineData("An Wen-hua|An", "An Wen-hua, age 45, 2024 and 60, was indicted.", "45?,60?")]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged (2024) and 60, was indicted.", "60?")]
    [InlineData("Or Wen-hua|Or", "Or Wen-hua, aged 45 or so, 60, was indicted.", "45?,60?")]
    [InlineData("In Wen-hua|In", "In Wen-hua, age in 2024: 60, was indicted.", "60?")]
    public void An_english_marker_reads_every_number_on_its_side_within_reach_up_to_a_mention(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("Chang Wen-hua", "年約60歲的Chang Wen-hua涉嫌詐欺。", "60?")]
    [InlineData("Chang Wen-hua", "被告Chang Wen-hua，年約60歲，涉嫌詐欺。", "60?")]
    [InlineData("John Smith", "John Smith（45歲）涉嫌詐欺。被告John Smith年約60歲。", "45,60?")]
    [InlineData("John Smith", "美籍男子John Smith年約60歲，涉嫌詐欺。", "60?")]
    public void A_latin_name_beside_chinese_characters_is_a_mention(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("He Wen-hua|He", "His brother said he, aged 45, was innocent.", "", "", true)]
    [InlineData("An Wen-hua|An", "Ryan, aged 45, was indicted.", "", "", true)]
    [InlineData("He Wen-hua|He", "He Wen-hua, aged 45, was indicted.", "45", "45", true)]
    [InlineData("He Wen-hua|He", "He, aged 45, was indicted.", "45", "", true)]
    [InlineData("Ou Wen-hua|Ou", "45-year-old Ou Wen-hua was indicted.", "45", "45", true)]
    [InlineData("Ou Wen-hua|Ou", "45-year-old Ou Wen-hua and 45-year-old Ou Li were indicted.", "45,45?", "45", false)]
    [InlineData("Ou Wen-hua|Ou", "Ou Wen-hua, aged 45, and Ou Li, aged 45, were indicted.", "45,45?", "45", false)]
    [InlineData("Chang Wen-hua", "60歲的Chang Wen-hua涉嫌詐欺。", "60", "60", true)]
    public void Every_reader_asks_one_mention_rule_and_reads_a_number_once(string name, string text, string ages, string fullFormAges, bool complete) =>
        Assert.Equal(fullFormAges, Written(AgesAre(name, text, ages, complete).FullFormAges));

    [Theory]
    [InlineData("John Connor|Connor", "O'Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("John Connor|Connor", "O’Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("John Connor|Connor", "O＇Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("O Wen-hua|O", "45-year-old O'Brien was indicted.", "45?", "", true)]
    [InlineData("John Smith", "45-year-old John Smith's brother was indicted.", "45?", "45?", true)]
    [InlineData("John Smith", "45歲的John Smith的兒子涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華", "45歲的張文華的「乾兒子」涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華", "45歲的張文華的（前）妻出庭作證。", "45?", "45?", true)]
    [InlineData("張文華", "該帳戶是45歲的張文華的。", "45", "45", true)]
    [InlineData("Chang Wen-hua", "45-year-old Chang Wen-hua̲ was indicted.", "45?", "45?", true)]
    [InlineData("John Smith", "John Smith's lawyer, aged 45, was indicted.", "45?", "", false)]
    [InlineData("張文華", "45歲的'張文華'涉嫌詐欺。", "45?", "", false)]
    [InlineData("John Smith", "“John Smith”（45歲）涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "'張文華'，45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("John Smith", "45-year-old 'John Smith' was indicted.", "45?", "", false)]
    [InlineData("John Smith", "Prosecutors said, \"John Smith, aged 45, was arrested.\"", "45", "45", true)]
    public void A_joined_or_possessive_name_leaves_its_age_uncertain(string name, string text, string ages, string fullFormAges, bool complete) =>
        Assert.Equal(fullFormAges, Written(AgesAre(name, text, ages, complete).FullFormAges));

    [Theory]
    [InlineData("張文華", "張文華男友45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華（男45歲）涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華，45歲(住臺北市)，涉嫌詐欺。", "45", "45", true)]
    [InlineData("歐陽勝", "歐陽勝男今年45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華 男45歲，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華男，45歲，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華男45歲、60歲涉嫌詐欺。", "60?,45?", "", false)]
    [InlineData("張文華", "張文華男子45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華男45歲(林大明60歲)涉嫌詐欺。", "60?,45?", "", false)]
    [InlineData("張文華", "張文華 男 45歲(住臺北市)涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華（男，45歲）涉嫌詐欺。", "45", "45", true)]
    public void A_gender_joined_to_the_name_may_be_part_of_it_and_leaves_the_age_uncertain(string name, string text, string ages, string fullFormAges, bool complete) =>
        Assert.Equal(fullFormAges, Written(AgesAre(name, text, ages, complete).FullFormAges));

    [Theory]
    [InlineData("Chang Wen-Hua|Chang", "45-year-old Chang Wen-Huason was indicted.", "45", "", true)]
    [InlineData("張文坦|張文", "45歲的張文坦明涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華|文華", "文華，45歲的張文華涉嫌詐欺。", "45", "45", true)]
    [InlineData("Li Ming|Ming-hua Chen", "45-year-old Li Ming-hua Chen was indicted.", "45?", "", false)]
    [InlineData("Chang Wen|Wen-hua", "Chang Wen-hua, aged 45, was indicted.", "45?", "", false)]
    [InlineData("An Chen|Chen An", "Police arrested man Chen An, aged 45, in Taipei.", "45", "45", true)]
    [InlineData("J. Smith", "45-year-old J. Smith was indicted.", "45", "", true)]
    [InlineData("Chen X", "45-year-old Chen X was indicted.", "45", "", true)]
    public void The_longest_occurrence_decides(string name, string text, string ages, string fullFormAges, bool complete) =>
        Assert.Equal(fullFormAges, Written(AgesAre(name, text, ages, complete).FullFormAges));
}
