using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using static Aml.Tests.Unit.PublicTextReading.StatedAgeAsserts;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsStated), typeof(NumberChains))]
public class LinkedAgeTests
{
    [Theory]
    [InlineData("張文華", "張文華，30至40歲。", "30?,40?")]
    [InlineData("張文華", "張文華30歲至40足歲涉嫌詐欺。", "30?,40?")]
    [InlineData("張文華", "張文華30歲至40之間。", "30?")]
    [InlineData("張文華", "張文華、王大同分別為年滿 30 至 40 歲、50歲。", "30?,40?")]
    [InlineData("Chang Wen-hua", "30 to 40 years old, Chang Wen-hua was indicted.", "30?,40?")]
    [InlineData("張文華", "三、四十歲的張文華涉嫌詐欺。", "3?,40?")]
    [InlineData("張文華", "張文華，40和50歲之間。", "40?,50?")]
    [InlineData("張文華", "40和50歲之間，張文華涉嫌詐欺。", "40?,50?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, male, aged 40 to 50, was indicted.", "40?,50?")]
    [InlineData("張文華", "30歲及40歲的張文華涉嫌詐欺。", "30?,40?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and John Smith, aged 20 and 60 respectively.", "20?,60?")]
    public void Every_number_of_a_range_or_a_choice_is_its_own_age(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData(" THROUGH ")]
    [InlineData("-through-")]
    [InlineData("－to－")]
    public void A_link_in_capitals_or_between_dashes_reads_both_numbers_as_ages_of_their_own(string link)
    {
        AgesAre("Chang Wen-hua", $"45{link}60-year-old Chang Wen-hua was indicted.", "45?,60?", complete: false);
        AgesAre("Chang Wen-hua", $"Chang Wen-hua, aged 45{link}60, was indicted.", "45?,60?", complete: false);
    }

    [Theory]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and two others, aged 45, 50, and 60.", "45?,50?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, sentenced to 10 years.", "45", true)]
    [InlineData("Chang Wen-hua", "On May 20, 2026, 45-year-old Chang Wen-hua was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 45, of Taipei, was indicted.", "", true)]
    [InlineData("Chang Wen-hua", "60, 45 years old, Chang Wen-hua was indicted.", "60?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 30, through 2025, served as director.", "30", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024-05-01, was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024.05.01, was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 05/01/2024, was indicted.", "45?,5?,1?", false)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 45, to 10 years in prison.", "45?,10?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 & 10 others, was indicted.", "45?,10?", false)]
    [InlineData("Chang Wen-hua", "On May 20, 45-year-old Chang Wen-hua was indicted.", "20?,45?", false)]
    [InlineData("Chang Wen-hua", "He fled in March. 25, 30-year-old Chang Wen-hua was indicted.", "25?,30?", false)]
    [InlineData("張文華", "5/20，45歲的張文華涉嫌詐欺。", "5?,20?,45?", false)]
    [InlineData("張文華", "依刑法第339條之4，45歲的張文華遭起訴。", "4?,45?", false)]
    [InlineData("張文華", "14:30，45歲的張文華遭警方逮捕。", "30?,45?", false)]
    [InlineData("張文華", "抽成百分之二十，45歲的張文華遭起訴。", "20?,45?", false)]
    [InlineData("Chang Wen-hua", "Fined $1,050, 45-year-old Chang Wen-hua was indicted.", "1?,50?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 50/55/60.", "45?,50?,55?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 150 and 60.", "45?,60?", false)]
    [InlineData("張文華", "五六十，六十歲的張文華涉嫌詐欺。", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45.5 and 60.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, and or and or and or 60.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "45‐year‐old Chang Wen-hua was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 45‐year‐old, was found.", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 60, 45 y/o, was indicted.", "60?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 0 and 60.", "45?,60?", false)]
    [InlineData("張文華", "1.5，3歲的張文華被發現。", "1?,3?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 六十.", "45?,60?", false)]
    [InlineData("張文華", "張文華（四十五，五十，五十五，六十歲）涉嫌詐欺。", "45?,50?,55?,60?", false)]
    [InlineData("張文華", "張文華，四十五至to六十歲，涉嫌詐欺。", "45?,60?", false)]
    public void Ages_joined_by_link_material_alone_are_each_uncertain(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("Chang Wen-hua, aged 3 months, was found.", "", false)]
    [InlineData("Chang Wen-hua, aged 3 months, died 20 May.", "", false)]
    [InlineData("Aged 3 months, Chang Wen-hua was found.", "", false)]
    [InlineData("Chang Wen-hua, aged 3 to 5 months, was found.", "3?", false)]
    [InlineData("Chang Wen-hua, 3-month-old, was found.", "", false)]
    [InlineData("The court sentenced Chang Wen-hua, aged 60, to 6 months in prison.", "60", true)]
    [InlineData("Chang Wen-hua, aged 60, and 2 weeks later fled.", "60", true)]
    [InlineData("The court sentenced Chang Wen-hua, aged 60 to 6 months in prison.", "60?", false)]
    [InlineData("Chang Wen-hua, aged 60 days after his arrest, confessed.", "", false)]
    [InlineData("Chang Wen-hua, aged 60—days after his arrest, confessed.", "60?", false)]
    [InlineData("Chang Wen-hua, aged 45, three weeks after the arrest, fled.", "45", true)]
    [InlineData("Chang Wen-hua, aged 60 — days after his arrest, confessed.", "60?", false)]
    [InlineData("Chang Wen-hua, aged 3.5 months, was found.", "", false)]
    [InlineData("Chang Wen-hua, aged 60, 6-month term.", "60", true)]
    [InlineData("Chang Wen-hua, age 60 — 6 months in prison.", "60?", false)]
    public void A_duration_in_months_weeks_or_days_is_no_age(string text, string ages, bool complete) =>
        AgesAre("Chang Wen-hua", text, ages, complete);

    [Theory]
    [InlineData("張文華", "４５，六十歲的張文華涉嫌詐欺。", "45?,60?", false)]
    [InlineData("張文華", "卅五，六十歲的張文華涉嫌詐欺。", "35?,60?", false)]
    [InlineData("張文華", "判刑10年，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "本屆排名第十，四十五歲的張文華獲選。", "10?,45?", false)]
    [InlineData("張文華", "被告王一，四十五歲的張文華涉嫌詐欺。", "1?,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60—2024 fraud case.", "60?", false)]
    [InlineData("Chang Wen-hua", "2024—60-year-old Chang Wen-hua was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024—60.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age (2024) 60, was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45, 2024𝟝, was indicted.", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45，was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "（Chang Wen-hua, aged 45）was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45; he was indicted.", "45", true)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 or so, 60, was indicted.", "45?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 (60), was indicted.", "45?,60?", false)]
    [InlineData("張文華", "罰金三十萬元，四十五歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "犯罪事實一，45歲的張文華涉嫌詐欺。", "1?,45?", false)]
    [InlineData("張文華", "張文華，年約三、五歲。", "3?,5?", false)]
    [InlineData("張文華", "張文華，約五 歲。", "5?", false)]
    [InlineData("張文華", "張文華，2024—60歲。", "60?", false)]
    public void Numbers_of_every_accepted_form_link_and_a_year_links_nothing(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    public static readonly TheoryData<string> Links =
    [
        "-", "‐", "‑", "‒", "–", "—", "―", "−", "－", "～", "〜", "~", "/", "／", "&", "＆", ",", "，", "、",
        "至", "到", "和", "或", "及", "與", "跟", "to", "or", "and", "through", "thru",
    ];

    [Theory]
    [MemberData(nameof(Links))]
    public void Two_numbers_are_uncertain_with_every_link(string link) =>
        Assert.All([link, $" {link} ", $", {link} "], spaced => Assert.All(["45{0}60-year-old Chang Wen-hua", "45{0}60歲的張文華"], form => BothUncertain(form, spaced, ",")));

    [Theory]
    [InlineData("45{0}60-year-old Chang Wen-hua")]
    [InlineData("Chang Wen-hua, aged 45{0}60")]
    [InlineData("Chang Wen-hua, 45{0}60 years old")]
    [InlineData("45{0}60歲的張文華")]
    [InlineData("四十五{0}六十歲的張文華")]
    public void Two_linked_numbers_are_uncertain_in_every_form(string form) =>
        Assert.All([",", ".", " respectively.", ";", " (", "，", "）", ""], following => Assert.All(["-", " or ", "、"], link => BothUncertain(form, link, following)));

    private static void BothUncertain(string form, string link, string following)
    {
        var name = form.Contains('張', StringComparison.Ordinal) ? "張文華" : "Chang Wen-hua";
        var text = form.Replace("{0}", link, StringComparison.Ordinal) + following;
        var ages = NewsStated.Read(text, [name]).Ages;

        Assert.True(ages.All(a => a.Uncertain) && ages.Any(a => a.Age == 45) && ages.Any(a => a.Age == 60), text);
    }

    [Theory]
    [InlineData("阮彥澄", "一、25歲的阮彥澄涉嫌詐欺。", "1?,25?")]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到案說明。", "25?,44?")]
    [InlineData("張文華", "張文華、王大同分別為30歲、44歲，張文華（45歲左右）否認犯行。", "45?,44?,30?")]
    [InlineData("阮彥澄", "阮彥澄（男）與王大同分別為25歲、44歲。", "25?")]
    [InlineData("阮彥澄", "1. 60歲的阮彥澄涉嫌詐欺。", "1?,60?")]
    [InlineData("阮彥澄", "1 60歲的阮彥澄涉嫌詐欺。", "1?,60?")]
    [InlineData("阮彥澄", "阮彥澄，114.05.20 25歲左右。", "114?,25?")]
    [InlineData("阮彥澄", "阮彥澄，2025-05-20 60歲左右。", "5?,20?,60?")]
    [InlineData("張文華", "22-2024-60歲的張文華涉嫌詐欺。", "60?")]
    [InlineData("張文華", "張文華，三十五歲至四十五歲至五十五歲至六十歲。", "35?,45?,55?,60?")]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲至30歲。", "25?,30?,44?")]
    [InlineData("Chang Wen-hua", "2026-03-01 — 60-year-old Chang Wen-hua was indicted.", "3?,1?,60?")]
    [InlineData("阮彥澄", "第100-25歲的阮彥澄涉嫌詐欺。", "100?,25?")]
    [InlineData("Chang Wen-hua", "May 1, '26 — 60-year-old Chang Wen-hua was indicted.", "1?,26?,60?")]
    public void List_numbering_a_date_or_a_respectively_list_gives_each_number_apart(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("李明之", "李明之五歲左右。", "5?", false)]
    [InlineData("李明之", "李明之五，60歲的李明之涉嫌詐欺。", "5?,60?", false)]
    [InlineData("林文周", "林文周八多歲。", "8-17?", false)]
    [InlineData("張文華", "涉案之五，60歲的張文華涉嫌詐欺。", "5?,60?", false)]
    [InlineData("張文華", "被告周八，60歲的張文華涉嫌詐欺。", "8?,60?", false)]
    [InlineData("張文華", "主嫌之一，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "上週三，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "星期五，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "禮拜六，45歲的張文華涉嫌詐欺。", "45", true)]
    [InlineData("張文華", "星期八，60歲的張文華涉嫌詐欺。", "8?,60?", false)]
    public void Only_a_weekday_or_a_part_numeral_is_no_number(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);
}
