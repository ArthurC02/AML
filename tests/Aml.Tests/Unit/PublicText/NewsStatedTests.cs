using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading;

namespace Aml.Tests.Unit.PublicText;

/// <summary>
/// The stated reading: what one item's text states next to the Profile's names, read from the text and the names alone
/// (identity-adjudication.md#age-stated-in-a-source, #birth-date-and-gender-stated-in-a-source,
/// #implausible-age-at-a-dated-document-advisory). Invented text.
/// </summary>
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

        var json = JsonSerializer.Serialize(r, CaseJson.Options);
        var back = JsonSerializer.Deserialize<NewsStated>(json, CaseJson.Options)!;

        Assert.Equivalent(r, back, strict: true);
        Assert.Equal(json, JsonSerializer.Serialize(back, CaseJson.Options));
        Assert.Contains("\"BIRTH_DATE\"", json, StringComparison.Ordinal);
    }
}
