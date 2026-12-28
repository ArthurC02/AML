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
