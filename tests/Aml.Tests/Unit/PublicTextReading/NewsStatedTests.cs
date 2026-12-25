using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsStated), typeof(StatedAges))]
public class NewsStatedTests
{
    private static string Identifiers(IEnumerable<NewsIdentifier> found) => string.Join("|", found.Select(i => $"{i.Kind}:{i.Text ?? i.Number}"));

    [Fact]
    public void A_birth_date_and_a_gender_next_to_a_full_name_are_read_in_both_variants_with_the_role_before_it()
    {
        var r = NewsStated.Read("被告張文華（男，民國69年5月20日生）涉嫌詐欺。", ["張文華"]);

        Assert.Equal("Gender:男|BirthDate:民國69年5月20日生", Identifiers(r.Identifiers));
        Assert.True(r.ReadsCompletely);
        Assert.Equal(["民國69年5月20日生"], r.FullFormBirthDates);
        Assert.Empty(r.Ages);
        Assert.Empty(r.FullFormAges);
        Assert.Equal(0, r.InvalidAges);
        Assert.Equal("被告", r.ChildRole);
    }

    [Fact]
    public void An_age_with_時年_is_the_age_at_the_event()
    {
        var r = NewsStated.Read("張文華時年45歲時涉嫌詐欺。", ["張文華"]);

        Assert.Equal([new StatedAge(45, StatedAtEventTime: true, Uncertain: false)], r.Ages);
        Assert.Equal([new StatedAge(45, StatedAtEventTime: true, Uncertain: false)], r.FullFormAges);
        Assert.Equal(0, r.InvalidAges);
        Assert.Null(r.ChildRole);
    }

    [Fact]
    public void An_age_next_to_a_two_character_alias_inside_another_name_is_uncertain_and_no_full_form_value()
    {
        var r = NewsStated.Read("林文華（30歲）涉嫌詐欺。", ["張文華", "文華"]);

        Assert.Equal([new StatedAge(30, StatedAtEventTime: false, Uncertain: true)], r.Ages);
        Assert.Empty(r.FullFormAges);
        Assert.Empty(r.FullFormBirthDates);
        Assert.Null(r.ChildRole);
    }

    [Theory]
    [InlineData("John Smith", "JOHN SMITH（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "1980年1月1日生", null)]
    [InlineData("Chang Wen-hua", "被告Chang Wen-Hua（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "", "被告")]
    [InlineData("John Connor|Connor", "O'Connor（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "", null)]
    [InlineData("An Wen-hua|An", "McAn（男，1980年1月1日生）涉嫌詐欺。", "", "", null)]
    [InlineData("Chang", "被害人chang未到庭。被告Chang涉嫌詐欺。", "", "", null)]
    [InlineData("John Smith|Smith", "McJohn Smith（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "", null)]
    [InlineData("Chang Wen-Hua|Chang", "被告Chang Wen-Huason涉嫌詐欺。", "", "", null)]
    [InlineData("John Smith", "'John Smith'（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "", null)]
    [InlineData("張文華", "林-'張文華'（男，1980年1月1日生）涉嫌詐欺。", "Gender:男|BirthDate:1980年1月1日生", "", null)]
    [InlineData("An Chen|Chen An", "Police arrested man Chen An（男，1980年1月1日生）.", "Gender:男|BirthDate:1980年1月1日生", "1980年1月1日生", null)]
    [InlineData("John|John*", "被告John*涉嫌詐欺。", "", "", null)]
    [InlineData("張文華", "「張文華（男，1980年1月1日生）涉嫌詐欺。」", "Gender:男|BirthDate:1980年1月1日生", "1980年1月1日生", null)]
    [InlineData("張文華", "「被告張文華」涉嫌詐欺。", "", "", "被告")]
    [InlineData("張文華", "法院認定「被害人係45歲女子」張文華否認。", "", "", null)]
    [InlineData("張文華", "張文華「（男，1980年1月1日生）係他人」", "", "", null)]
    public void Identifiers_and_the_child_role_are_read_beside_a_mention(string name, string text, string identifiers, string fullFormBirthDates, string? childRole)
    {
        var r = NewsStated.Read(text, name.Split('|'));
        Assert.Equal(identifiers, Identifiers(r.Identifiers));
        Assert.Equal(fullFormBirthDates, string.Join("|", r.FullFormBirthDates));
        Assert.Equal(childRole, r.ChildRole);
    }

    [Theory]
    [InlineData("Ou Wen-hua|OU WEN-HUA|Ou", "Ou Wen-hua, aged 150, was indicted.")]
    [InlineData("張文華|張文華|文華", "張文華，150歲，涉嫌詐欺。")]
    public void A_number_that_is_no_age_counts_once(string name, string text) =>
        Assert.Equal(1, NewsStated.Read(text, name.Split('|')).InvalidAges);

    [Fact]
    public void A_text_without_the_name_gives_an_empty_complete_reading()
    {
        var r = NewsStated.Read("李大同（50歲，民國65年生）涉嫌詐欺。", ["張文華"]);

        Assert.Equal((0, true, 0, 0, 0, 0, (string?)null),
            (r.Identifiers.Count, r.ReadsCompletely, r.Ages.Count, r.InvalidAges, r.FullFormBirthDates.Count, r.FullFormAges.Count, r.ChildRole));
    }

    [Theory]
    [InlineData("王大同（45歲左右）與張文華涉嫌詐欺。")]
    [InlineData("王大同、李小明分別為44歲、45涉嫌詐欺，張文華否認。")]
    [InlineData("張文華等人分別為44歲、45歲。")]
    [InlineData("張文華25歲那年涉案。")]
    [InlineData("時年約 30 歲的張文華涉嫌詐欺。")]
    [InlineData("張文華時年約45歲涉嫌詐欺。")]
    [InlineData("Chang Wen-hua was in his 40s.")]
    [InlineData("Chang Wen-hua, aged 45 at the time, was indicted.")]
    public void An_age_left_unread_in_the_sentence_leaves_the_item_incomplete(string text) =>
        Assert.False(NewsStated.Read(text, ["張文華", "Chang Wen-hua"]).ReadsCompletely);

    [Theory]
    [InlineData("張文華", "張文華30歲時的照片昨日曝光。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時以上述手法涉嫌詐欺。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時左右離職。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時至35歲間擔任董事。", "30@event,35?", false)]
    [InlineData("張文華", "時年30歲的張文華（45歲左右）涉嫌詐欺。", "30@event,45?", false)]
    [InlineData("張文華", "時年30歲及40歲的張文華涉嫌詐欺。", "40?", false)]
    [InlineData("張文華", "張文華，時年20歲，現45歲左右。", "20@event,45?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲或45歲時涉嫌詐欺。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，時年45歲或25歲。", "25?", false)]
    public void An_age_at_the_event_is_read_as_such_and_drops_only_its_own_number(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "李四（45歲）、張文華（30歲）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "張文華，45歲、30歲左右。", "45,30?", false)]
    [InlineData("張文華", "30歲的張文華（45歲左右）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "30歲的張文華（40至50歲）涉嫌詐欺。", "30,40?,50?", false)]
    [InlineData("Chang Wen-hua", "30-year-old Chang Wen-hua, aged 40 to 50, was indicted.", "30,40?,50?", false)]
    public void A_closed_age_and_an_unread_one_beside_it_are_both_read(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("阮彥澄", "阮彥澄，25歲到2025年仍未歸案。", "25?", false)]
    [InlineData("張文華", "張文華45歲到案說明。", "45?", false)]
    [InlineData("張文華", "張文華，45歲－退休教師。", "45?", false)]
    [InlineData("張文華", "張文華，45歲的他涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華，3歲女兒走失。", "3?", false)]
    [InlineData("張文華", "張文華，45歲以上。", "45?", false)]
    [InlineData("張文華", "張文華，30歲的被告李四否認犯行。", "30?", false)]
    [InlineData("張文華", "被告（45歲）張文華涉嫌詐欺。", "45?", false)]
    public void An_age_after_the_name_without_a_terminator_is_an_uncertain_age(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "張文華（約45歲）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華，不到30歲即涉嫌詐欺。", "30?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged about 45, was indicted.", "45?", false)]
    [InlineData("張文華", "張文華（男，約45歲）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "檢方指出，45歲左右的張文華涉嫌詐欺。", "45?", false)]
    [InlineData("弗拉基米爾", "弗拉基米爾（45歲左右）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "45歲左右，張文華涉嫌詐欺。", "45?", false)]
    [InlineData("阮彥澄", "阮彥澄（約25歲）與王大同分別判處有期徒刑。", "25?", false)]
    [InlineData("阮彥澄", "最多38歲的阮彥澄涉嫌詐欺。", "38?", false)]
    [InlineData("阮彥澄", "其餘38歲的阮彥澄涉嫌詐欺。", "38?", false)]
    public void An_approximation_or_threshold_of_one_number_is_that_number_uncertain(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("阮彥澄", "警方找不到25歲的阮彥澄。", "25?", false)]
    [InlineData("張文華", ">30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "＋30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("Chang Wen-hua", ">30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "roughly 30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "approx. 30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "over-30-year-old Chang Wen-hua was indicted.", "30?", false)]
    public void A_number_before_the_name_that_starts_no_clause_is_an_uncertain_age(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("李四", "李四 60歲左右。", "60?", false)]
    [InlineData("林百", "林百 25歲左右。", "25?", false)]
    [InlineData("張三", "張三、25歲左右。", "25?", false)]
    [InlineData("張文1", "張文1 60歲左右。", "60?", false)]
    public void The_walk_from_the_unit_stops_at_a_mention(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張正一", "張正一，45歲，涉嫌詐欺。", "45", true)]
    [InlineData("林文九", "林文九，四十五歲，涉嫌詐欺。", "45", true)]
    [InlineData("張正一", "張正一 45歲", "45", true)]
    [InlineData("林文九", "林文九, 45 years old, was indicted.", "45", true)]
    [InlineData("張文1", "張文1，45歲，涉嫌詐欺。", "45", true)]
    public void The_walk_from_a_closed_form_never_enters_its_name(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "張文華，30至40歲。", "30?,40?", false)]
    [InlineData("張文華", "張文華，40和50歲之間。", "40?,50?", false)]
    [InlineData("張文華", "張文華30歲至40足歲涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "張文華30歲至40之間。", "30?", false)]
    [InlineData("張文華", "張文華、王大同分別為年滿 30 至 40 歲、50歲。", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, male, aged 40 to 50, was indicted.", "40?,50?", false)]
    [InlineData("張文華", "40和50歲之間，張文華涉嫌詐欺。", "40?,50?", false)]
    [InlineData("Chang Wen-hua", "30 to 40 years old, Chang Wen-hua was indicted.", "30?,40?", false)]
    [InlineData("張文華", "三、四十歲的張文華涉嫌詐欺。", "3?,40?", false)]
    [InlineData("張文華", "30歲及40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and John Smith, aged 20 and 60 respectively.", "20?,60?", false)]
    public void Every_number_of_a_range_or_a_choice_is_its_own_age(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData(" THROUGH ")]
    [InlineData("-through-")]
    [InlineData("－to－")]
    public void A_link_in_capitals_or_between_dashes_reads_both_numbers_as_ages_of_their_own(string link)
    {
        AgesAre("Chang Wen-hua", $"45{link}60-year-old Chang Wen-hua was indicted.", "45?,60?", false);
        AgesAre("Chang Wen-hua", $"Chang Wen-hua, aged 45{link}60, was indicted.", "45?,60?", false);
    }

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and two others, aged 45, 50, and 60.", "45?,50?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, sentenced to 10 years.", "45", true)]
    [InlineData("Chang Wen-hua", "On May 20, 2026, 45-year-old Chang Wen-hua was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 45, of Taipei, was indicted.", "", true)]
    [InlineData("Chang Wen-hua", "60, 45 years old, Chang Wen-hua was indicted.", "60?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 60, 45 y/o, was indicted.", "60?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 30, through 2025, served as director.", "30", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024-05-01, was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 45, to 10 years in prison.", "45?,10?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 & 10 others, was indicted.", "45?,10?", false)]
    [InlineData("Chang Wen-hua", "On May 20, 45-year-old Chang Wen-hua was indicted.", "20?,45?", false)]
    [InlineData("Chang Wen-hua", "He fled in March. 25, 30-year-old Chang Wen-hua was indicted.", "25?,30?", false)]
    [InlineData("張文華", "5/20，45歲的張文華涉嫌詐欺。", "5?,20?,45?", false)]
    [InlineData("張文華", "依刑法第339條之4，45歲的張文華遭起訴。", "4?,45?", false)]
    [InlineData("張文華", "14:30，45歲的張文華遭警方逮捕。", "30?,45?", false)]
    [InlineData("張文華", "抽成百分之二十，45歲的張文華遭起訴。", "20?,45?", false)]
    [InlineData("Chang Wen-hua", "Fined $1,050, 45-year-old Chang Wen-hua was indicted.", "1?,50?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60 — days after his arrest, confessed.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 50/55/60.", "45?,50?,55?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 150 and 60.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 0 and 60.", "45?,60?", false)]
    [InlineData("張文華", "五六十，六十歲的張文華涉嫌詐欺。", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45.5 and 60.", "45?,60?", false)]
    [InlineData("張文華", "1.5，3歲的張文華被發現。", "1?,3?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 六十.", "45?,60?", false)]
    [InlineData("張文華", "張文華（四十五，五十，五十五，六十歲）涉嫌詐欺。", "45?,50?,55?,60?", false)]
    [InlineData("張文華", "張文華，四十五至to六十歲，涉嫌詐欺。", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, and or and or and or 60.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "45‐year‐old Chang Wen-hua was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 45‐year‐old, was found.", "45?", false)]
    public void Ages_joined_by_link_material_alone_are_each_uncertain(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3 months, was found.", "", false)]
    [InlineData("Chang Wen-hua", "Aged 3 months, Chang Wen-hua was found.", "", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3.5 months, was found.", "", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3 to 5 months, was found.", "3?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 3-month-old, was found.", "", false)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60, to 6 months in prison.", "60", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60, and 2 weeks later fled.", "60", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60, 6-month term.", "60", true)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60 to 6 months in prison.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 60 — 6 months in prison.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60 days after his arrest, confessed.", "", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, three weeks after the arrest, fled.", "45", true)]
    public void A_duration_in_months_weeks_or_days_is_no_age(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "４５，六十歲的張文華涉嫌詐欺。", "45?,60?", false)]
    [InlineData("張文華", "卅五，六十歲的張文華涉嫌詐欺。", "35?,60?", false)]
    [InlineData("張文華", "判刑10年，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "罰金三十萬元，四十五歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "本屆排名第十，四十五歲的張文華獲選。", "10?,45?", false)]
    [InlineData("張文華", "被告王一，四十五歲的張文華涉嫌詐欺。", "1?,45?", false)]
    [InlineData("張文華", "犯罪事實一，45歲的張文華涉嫌詐欺。", "1?,45?", false)]
    [InlineData("張文華", "張文華，年約三、五歲。", "3?,5?", false)]
    [InlineData("張文華", "張文華，約五多歲。", "5-14?", false)]
    [InlineData("張文華", "張文華，約五 歲。", "5?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 05/01/2024, was indicted.", "45?,5?,1?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024.05.01, was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60—2024 fraud case.", "60?", false)]
    [InlineData("Chang Wen-hua", "2024—60-year-old Chang Wen-hua was indicted.", "60?", false)]
    [InlineData("張文華", "張文華，2024—60歲。", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024—60.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age (2024) 60, was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60—days after his arrest, confessed.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45，was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "（Chang Wen-hua, aged 45）was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45; he was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 or so, 60, was indicted.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 (60), was indicted.", "45?,60?", false)]
    public void Numbers_of_every_accepted_form_link_and_a_date_part_links_nothing(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    public static readonly TheoryData<string> Links =
    [
        "-", "‐", "‑", "‒", "–", "—", "―", "−", "－", "～", "〜", "~", "/", "／", "&", "＆", ",", "，", "、",
        "至", "到", "和", "或", "及", "與", "跟", "to", "or", "and", "through", "thru",
    ];

    public static TheoryData<string, string> FormsAndFollowings()
    {
        string[] forms = ["45{0}60-year-old Chang Wen-hua", "Chang Wen-hua, aged 45{0}60", "Chang Wen-hua, 45{0}60 years old", "45{0}60歲的張文華", "四十五{0}六十歲的張文華"];
        string[] followings = [",", ".", " respectively.", ";", " (", "，", "）", ""];
        var data = new TheoryData<string, string>();
        foreach (var (form, following) in forms.SelectMany(_ => followings, (f, g) => (f, g))) data.Add(form, following);
        return data;
    }

    [Theory]
    [MemberData(nameof(FormsAndFollowings))]
    public void Two_linked_numbers_are_uncertain_in_every_form(string form, string following) =>
        Assert.All(["-", " or ", "、"], link => BothUncertain(form, link, following));

    [Theory]
    [MemberData(nameof(Links))]
    public void Two_numbers_are_uncertain_with_every_link(string link) =>
        Assert.All([link, $" {link} ", $", {link} "], spaced => Assert.All(["45{0}60-year-old Chang Wen-hua", "45{0}60歲的張文華"], form => BothUncertain(form, spaced, ",")));

    private static void BothUncertain(string form, string link, string following)
    {
        var name = form.Contains('張', StringComparison.Ordinal) ? "張文華" : "Chang Wen-hua";
        var text = form.Replace("{0}", link, StringComparison.Ordinal) + following;
        var ages = NewsStated.Read(text, [name]).Ages;

        Assert.True(ages.All(a => a.Uncertain) && ages.Any(a => a.Age == 45) && ages.Any(a => a.Age == 60), text);
    }

    [Theory]
    [InlineData("阮彥澄", "一、25歲的阮彥澄涉嫌詐欺。", "1?,25?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到案說明。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲至30歲。", "25?,30?,44?", false)]
    [InlineData("張文華", "張文華、王大同分別為30歲、44歲，張文華（45歲左右）否認犯行。", "45?,44?,30?", false)]
    [InlineData("阮彥澄", "阮彥澄（男）與王大同分別為25歲、44歲。", "25?", false)]
    [InlineData("阮彥澄", "1. 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "1 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "阮彥澄，114.05.20 25歲左右。", "114?,25?", false)]
    [InlineData("阮彥澄", "阮彥澄，2025-05-20 60歲左右。", "5?,20?,60?", false)]
    [InlineData("Chang Wen-hua", "2026-03-01 — 60-year-old Chang Wen-hua was indicted.", "3?,1?,60?", false)]
    [InlineData("阮彥澄", "第100-25歲的阮彥澄涉嫌詐欺。", "100?,25?", false)]
    [InlineData("Chang Wen-hua", "May 1, '26 — 60-year-old Chang Wen-hua was indicted.", "1?,26?,60?", false)]
    public void List_numbering_a_date_or_a_respectively_list_gives_each_number_apart(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "張文華，40多歲。", "40-49?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, in his 40s, was indicted.", "40-49?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲多次涉嫌詐欺。", "25?", false)]
    [InlineData("張文華", "張文華（男，幾十歲）涉嫌詐欺。", "10?", false)]
    [InlineData("張文華", "警方調查，40多歲的張文華涉嫌詐欺。", "40-49?", false)]
    [InlineData("Chang Wen-hua", "In his 40s, Chang Wen-hua was indicted.", "40-49?", false)]
    [InlineData("阮彥澄", "60+歲的阮彥澄涉嫌詐欺。", "60-69?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、60+歲。", "25?,60-69?", false)]
    [InlineData("張文華", "張文華，數十歲。", "10?", false)]
    [InlineData("張文華", "張文華，十幾歲。", "10-19?", false)]
    [InlineData("張文華", "張文華，十數歲。", "10-19?", false)]
    [InlineData("張文華", "張文華，40餘歲。", "40-49?", false)]
    [InlineData("張文華", "張文華，40余歲。", "40-49?", false)]
    [InlineData("阮彥澄", "阮彥澄等人全數十八歲。", "18?", false)]
    [InlineData("阮彥澄", "全數十八歲的阮彥澄等人涉嫌詐欺。", "18?", false)]
    [InlineData("阮彥澄", "阮彥澄（60＋歲）涉嫌詐欺。", "60-69?", false)]
    [InlineData("張文華", "張文華，115多歲。", "115-120?", false)]
    [InlineData("張文華", "張文華，120多歲。", "120?", false)]
    public void A_vague_word_or_a_plus_directly_after_the_number_widens_it(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "張文華，二十五六歲。", "", false)]
    [InlineData("張文華", "五六十歲的張文華涉嫌詐欺。", "", false)]
    [InlineData("張文華", "王大同、張文華分別為44歲、五六十歲。", "44?", false)]
    [InlineData("張文華", "王大同、張文華分別為七八十歲、45歲。", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3٥, was found.", "", false)]
    [InlineData("Chang Wen-hua", "٥3-year-old Chang Wen-hua was found.", "", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、150歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲或五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲及0歲。", "25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 150 or 25, was indicted.", "25?", false)]
    public void A_number_that_does_not_parse_or_is_no_age_drops_only_itself(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 - a retired teacher", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 to the court's surprise", "45?", false)]
    [InlineData("Chang Wen-hua", "Aged 45+, Chang Wen-hua was indicted.", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 60, was arrested on 20 May 2026.", "60?,20?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged over 25, faces 50 counts.", "25?,50?", false)]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua (60 years old) was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua, 60 y/o, was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60 to 10 years in prison.", "60?,10?", false)]
    public void An_english_marker_reads_every_number_on_its_side_within_reach_and_their_chains(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age (2024.05.01) 60, was indicted.", "5?,1?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged as of 2024-05-01: 60.", "5?,1?,60?", false)]
    public void An_english_marker_reads_past_a_whole_date(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged 45, and 60.", "45?,60?", false)]
    [InlineData("To Wen-hua|To", "To Wen-hua, aged 45 to 60.", "45?,60?", false)]
    [InlineData("Or Wen-hua|Or", "45 or 60-year-old Or Wen-hua was indicted.", "45?,60?", false)]
    [InlineData("Ou Wen-hua|Ou", "45 through 60-year-old Ou Wen-hua was indicted.", "45?,60?", false)]
    public void A_mention_inside_a_link_word_leaves_the_link(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Ou Wen-hua|Ou", "Ou Wen-hua, aged about 60, was indicted.", "60?", false)]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged 45 (and 60), was indicted.", "45?,60?", false)]
    [InlineData("An Wen-hua|An", "An Wen-hua, age 45, 2024 and 60, was indicted.", "45?,60?", false)]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged (2024) and 60, was indicted.", "60?", false)]
    [InlineData("Or Wen-hua|Or", "Or Wen-hua, aged 45 or so, 60, was indicted.", "45?,60?", false)]
    [InlineData("To Wen-hua|To", "To Wen-hua, aged up to 60, was indicted.", "60?", false)]
    [InlineData("An Wen-hua|An", "An Wen-hua, aged an estimated 60, was indicted.", "60?", false)]
    [InlineData("No Wen-hua|No", "No Wen-hua, aged no more than 60, was indicted.", "60?", false)]
    [InlineData("Thomas More|More", "Thomas More, aged more than 60, was indicted.", "60?", false)]
    [InlineData("So Wen-hua|So", "So Wen-hua, 45 or so years old, was indicted.", "45?", false)]
    [InlineData("In Wen-hua|In", "In Wen-hua, age in 2024: 60, was indicted.", "60?", false)]
    [InlineData("To Wen-hua|To", "TO WEN-HUA, AGED UP TO 60, WAS INDICTED.", "", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 6 months ago: 60, was indicted.", "", false)]
    [InlineData("Up Wen-hua|Up", "Up Wen-hua, aged up to 60, was indicted.", "60?", false)]
    [InlineData("At Wen-hua|At", "At Wen-hua, aged at least 60, was indicted.", "60?", false)]
    [InlineData("Less Wen-hua|Less", "Less Wen-hua, aged less than 60, was indicted.", "60?", false)]
    [InlineData("As Wen-hua|As", "As Wen-hua, aged as of 2024-05-01: 60, was indicted.", "5?,1?,60?", false)]
    [InlineData("Of Wen-hua|Of", "Of Wen-hua, age of 60, was indicted.", "60?", false)]
    public void A_mention_inside_a_word_or_a_lowercase_link_word_bounds_nothing(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua", "年約60歲的Chang Wen-hua涉嫌詐欺。", "60?", false)]
    [InlineData("Chang Wen-hua", "被告Chang Wen-hua，年約60歲，涉嫌詐欺。", "60?", false)]
    [InlineData("John Smith", "美籍男子John Smith年約60歲，涉嫌詐欺。", "60?", false)]
    [InlineData("John Smith", "John Smith（45歲）涉嫌詐欺。被告John Smith年約60歲。", "45,60?", false)]
    public void A_latin_name_beside_chinese_characters_is_a_mention(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("He Wen-hua|He", "His brother said he, aged 45, was innocent.", "", "", true)]
    [InlineData("An Wen-hua|An", "Ryan, aged 45, was indicted.", "", "", true)]
    [InlineData("Chang Wen-hua|Chang", "chang, aged 45, was indicted.", "", "", true)]
    [InlineData("He Wen-hua|He", "He Wen-hua, aged 45, was indicted.", "45", "45", true)]
    [InlineData("He Wen-hua|He", "He, aged 45, was indicted.", "45", "", true)]
    [InlineData("Ou Wen-hua|Ou", "45-year-old Ou Wen-hua was indicted.", "45", "45", true)]
    [InlineData("Ou Wen-hua|Ou", "45-year-old Ou Wen-hua and 45-year-old Ou Li were indicted.", "45,45?", "45", false)]
    [InlineData("Ou Wen-hua|Ou", "Ou Wen-hua, aged 45, and Ou Li, aged 45, were indicted.", "45,45?", "45", false)]
    [InlineData("Chang Wen-hua", "60歲的Chang Wen-hua涉嫌詐欺。", "60", "60", true)]
    public void Every_reader_asks_one_mention_rule_and_reads_a_number_once(string name, string text, string ages, string fullFormAges, bool complete)
    {
        var r = NewsStated.Read(text, name.Split('|'));
        Assert.Equal(complete, r.ReadsCompletely);
        Assert.Equal(ages, string.Join(",", r.Ages.Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));
        Assert.Equal(fullFormAges, string.Join(",", r.FullFormAges.Select(a => $"{a.Age}{(a.Uncertain ? "?" : "")}")));
    }

    [Theory]
    [InlineData("John Connor|Connor", "O'Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("John Connor|Connor", "O’Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("O Wen-hua|O", "45-year-old O'Brien was indicted.", "45?", "", true)]
    [InlineData("John Smith", "45-year-old John Smith's brother was indicted.", "45?", "45?", true)]
    [InlineData("John Smith", "45歲的John Smith的兒子涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華", "45歲的張文華的兒子涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("Chang Wen-hua", "45-year-old Chang Wen-hua̲ was indicted.", "45?", "45?", true)]
    [InlineData("John Smith", "45-year-old John Smith was indicted.", "45", "45", true)]
    [InlineData("John Smith", "John Smith's lawyer, aged 45, was indicted.", "45?", "", false)]
    [InlineData("John Smith", "'John Smith', aged 45, was indicted.", "45?", "", false)]
    [InlineData("John Smith", "John Smith, aged 45, was indicted.", "45", "45", true)]
    [InlineData("張文華", "該帳戶是45歲的張文華的。", "45", "45", true)]
    [InlineData("John Jones", "45-year-old John Jones' brother was indicted.", "45?", "45?", true)]
    [InlineData("John Connor|Connor", "O‘Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("John Connor|Connor", "O＇Connor, aged 45, was indicted.", "45?", "", true)]
    [InlineData("John Smith", "Chang-'John Smith', aged 45, was indicted.", "45?", "", false)]
    [InlineData("John Smith", "45-year-old John Smith'-Lin was indicted.", "45?", "45?", true)]
    [InlineData("張文華", "45歲的張文華的「乾兒子」涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華", "45歲的張文華的（前）妻出庭作證。", "45?", "45?", true)]
    [InlineData("張文華", "'張文華'，45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "45歲的'張文華'涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "「張文華」，45歲，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "45歲的「張文華」涉嫌詐欺。", "45", "45", true)]
    [InlineData("John Smith", "45-year-old 'John Smith' was indicted.", "45?", "", false)]
    [InlineData("John Smith", "“John Smith”（45歲）涉嫌詐欺。", "45", "45", true)]
    [InlineData("John Smith", "“John Smith”, aged 45, was indicted.", "45", "45", true)]
    [InlineData("張文華", "檢方指出，「張文華，45歲，涉嫌詐欺。」", "45", "45", true)]
    [InlineData("張文華", "檢方指稱「45歲的張文華」涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "他說：“該帳戶是45歲的張文華的”。", "45", "45", true)]
    [InlineData("John Smith", "Prosecutors said, \"John Smith, aged 45, was arrested.\"", "45", "45", true)]
    [InlineData("John Jones", "45-year-old 'John Jones' brother' was indicted.", "45?", "", false)]
    [InlineData("張文華", "張文華男45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華男45歲、60歲涉嫌詐欺。", "60?,45?", "", false)]
    [InlineData("張文華", "張文華男友45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華男子45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華男，45歲、60歲涉嫌詐欺。", "45,60?", "45", false)]
    [InlineData("張文華", "張文華（男45歲）涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華男45歲(住臺北市)涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華，45歲(住臺北市)，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華男45歲(林大明60歲)涉嫌詐欺。", "60?,45?", "", false)]
    [InlineData("歐陽勝", "歐陽勝男今年45歲，涉嫌詐欺。", "45?", "", false)]
    [InlineData("張文華", "張文華 男 45歲(住臺北市)涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華 男45歲，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華男，45歲，涉嫌詐欺。", "45", "45", true)]
    [InlineData("張文華", "張文華（男，45歲）涉嫌詐欺。", "45", "45", true)]
    public void A_joined_or_possessive_name_leaves_its_age_uncertain(string name, string text, string ages, string fullFormAges, bool complete) =>
        Every_reader_asks_one_mention_rule_and_reads_a_number_once(name, text, ages, fullFormAges, complete);

    [Theory]
    [InlineData("Chang Wen-hua|Chang", "45-year-old Chang Wen-hua-Lin was indicted.", "45?", "45?", true)]
    [InlineData("Chang Wen-Hua|Chang", "45-year-old Chang Wen-Huason was indicted.", "45", "", true)]
    [InlineData("張文坦|張文", "45歲的張文坦明涉嫌詐欺。", "45?", "45?", true)]
    [InlineData("張文華|文華", "文華，45歲的張文華涉嫌詐欺。", "45", "45", true)]
    [InlineData("Li Ming|Ming-hua Chen", "45-year-old Li Ming-hua Chen was indicted.", "45?", "", false)]
    [InlineData("Chang Wen|Wen-hua", "Chang Wen-hua, aged 45, was indicted.", "45?", "", false)]
    [InlineData("Chang Wen-hua|CHANG WEN-HUA", "Chang Wen-hua, aged 45, was indicted.", "45", "45", true)]
    [InlineData("An Chen|Chen An", "Police arrested man Chen An, aged 45, in Taipei.", "45", "45", true)]
    [InlineData("Chen An|Chen", "45-year-old Chen and his partner were indicted.", "45", "", true)]
    [InlineData("J. Smith", "45-year-old J. Smith was indicted.", "45", "", true)]
    [InlineData("Chen X", "45-year-old Chen X was indicted.", "45", "", true)]
    [InlineData("Mr. Smith", "Mr. Smith, aged 45, was indicted.", "45", "45", true)]
    public void The_longest_occurrence_decides(string name, string text, string ages, string fullFormAges, bool complete) =>
        Every_reader_asks_one_mention_rule_and_reads_a_number_once(name, text, ages, fullFormAges, complete);

    [Fact]
    public void A_lower_case_word_equal_to_an_alias_is_no_mention() =>
        AgesAre("He Wen-hua|He", "Chang Wen-hua, aged 45, said he was innocent.", "", true);

    [Theory]
    [InlineData("Chang Wen-hua, aged 3 months, died 20 May.")]
    [InlineData("Chang Wen-hua, aged 60 days, faced 5 counts.")]
    public void A_duration_nearest_an_english_marker_gives_no_age(string text) => AgesAre("Chang Wen-hua", text, "", false);

    [Theory]
    [InlineData("李明之", "李明之五歲左右。", "5?", false)]
    [InlineData("李明之", "李明之五，60歲的李明之涉嫌詐欺。", "5?,60?", false)]
    [InlineData("林文周", "林文周八多歲。", "8-17?", false)]
    [InlineData("張文華", "涉案之五，60歲的張文華涉嫌詐欺。", "5?,60?", false)]
    [InlineData("張文華", "被告周八，60歲的張文華涉嫌詐欺。", "8?,60?", false)]
    [InlineData("張文華", "星期八，60歲的張文華涉嫌詐欺。", "8?,60?", false)]
    [InlineData("張文華", "主嫌之一，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "上週三，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "星期五，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "禮拜六，45歲的張文華涉嫌詐欺。", "45", true)]
    public void Only_a_weekday_or_a_part_numeral_is_no_number(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "22-2024-60歲的張文華涉嫌詐欺。", "60?", false)]
    [InlineData("張文華", "張文華，三十五歲至四十五歲至五十五歲至六十歲。", "35?,45?,55?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024𝟝, was indicted.", "45?", false)]
    public void The_walk_stops_at_a_year_and_takes_a_number_whole(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3.5, was found.", "3?", false)]
    [InlineData("張文華", "2.5歲的張文華被發現。", "2?", false)]
    public void A_decimal_fraction_is_dropped(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    private static void AgesAre(string name, string text, string ages, bool complete)
    {
        var r = NewsStated.Read(text, name.Split('|'));
        Assert.Equal(complete, r.ReadsCompletely);
        Assert.Equal(ages, string.Join(",", r.Ages.Select(a => $"{a.Age}{(a.Upper > a.Age ? $"-{a.Upper}" : "")}{(a.StatedAtEventTime ? "@event" : "")}{(a.Uncertain ? "?" : "")}")));
    }

    [Fact]
    public void The_reading_survives_a_JSON_round_trip()
    {
        var r = NewsStated.Read("被告張文華（男，民國69年5月20日生，身分證統一編號：A123456789號），45歲的張文華遭起訴。", ["張文華"]);

        var json = JsonSerializer.Serialize(r, AmlJson.Options);
        var back = JsonSerializer.Deserialize<NewsStated>(json, AmlJson.Options)!;

        Assert.Equivalent(r, back, strict: true);
        Assert.Equal(json, JsonSerializer.Serialize(back, AmlJson.Options));
        Assert.Contains("\"BIRTH_DATE\"", json, StringComparison.Ordinal);
    }
}
