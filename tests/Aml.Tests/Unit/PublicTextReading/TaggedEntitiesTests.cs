using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.NewsModelInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(TaggedEntities))]
public class TaggedEntitiesTests
{
    private static Dictionary<string, string> Roles(string tagged) =>
        tagged.Split('|').Select(t => t.Split('=')).ToDictionary(t => t[0], t => t.Length > 1 ? t[1] : Suspect);

    private static string Written(NewsModelEntity e) => $"{e.Name}{e.Mentions}{string.Concat(e.OtherForms.Select(f => "+" + f))}";

    [Theory]
    [InlineData("a one-character fragment and an account", "王大明以人頭戶收款，林也到場。", "王大明|人頭戶=ORG-Other|林=PER-Other", "王大明1")]
    [InlineData("a fragment of a name and a span over it", "王大明遭起訴。大明否認，王大明等三人交保。", "王大明等|王大明|大明=PER-Other", "王大明3+大明+王大明等")]
    [InlineData("a fragment inside two names", "王大明與陳大明見面，大明先離開；約翰到場。", "王大明|陳大明=PER-Victim|大明=PER-Other|約翰=PER-Other", "王大明1 約翰1 陳大明1")]
    [InlineData("quote marks and a role word", "「王大明」遭起訴，被告王大明否認。", "「王大明」|被告王大明", "王大明2")]
    [InlineData("a longer role word", "被告人王大明遭起訴，上訴人王大明否認。", "被告人王大明|上訴人王大明", "王大明2")]
    [InlineData("a bare role word with one person of the party", "被告王大明涉嫌詐欺。被告否認。", "王大明|被告", "王大明3+被告")]
    [InlineData("a bare role word with two", "被告王大明、陳小華涉嫌詐欺。被告否認。", "王大明|陳小華|被告", "王大明1 陳小華1")]
    [InlineData("three spellings of a mask", "王○○遭起訴，王ＯＯ交保，王OO否認。", "王○○|王ＯＯ|王OO", "王○○3+王OO")]
    [InlineData("a half-width mask first", "王OO遭起訴，王○○交保。", "王OO|王○○", "王○○2+王OO")]
    [InlineData("a cut mask and an anonymised form", "王OO遭起訴，王○○交保，王○否認，王嫌坦承。", "王OO|王○○|王○|王嫌", "王○○4+王OO+王○+王嫌")]
    [InlineData("an anonymised form of one full name", "王○○遭逮捕，王嫌坦承犯行。", "王○○|王嫌", "王○○2+王嫌")]
    [InlineData("an anonymised form of two full names", "王大明、王小華遭逮捕，王嫌坦承犯行。", "王大明|王小華|王嫌", "王大明1 王嫌1 王小華1")]
    [InlineData("an anonymised form of another role", "法官王大明審理，王姓被告否認。", "王大明=PER-Official|王姓被告", "王大明1 王姓被告1")]
    [InlineData("a rare surname", "仇○○遭逮捕，仇某坦承犯行。", "仇○○|仇某", "仇○○2+仇某")]
    [InlineData("anonymised forms alone", "王姓男子遭逮捕，王姓女子交保，王姓否認。", "王姓男子|王姓女子|王姓", "王姓1 王姓女子1 王姓男子1")]
    [InlineData("a character that follows a name", "王明犯詐欺罪，王明遭起訴。", "王明犯|王明", "王明2+王明犯")]
    [InlineData("a character that belongs to a name", "王明華遭起訴，王明否認。", "王明華|王明=PER-Other", "王明1 王明華1")]
    [InlineData("a fragment of a name of another shape", "阿莫伊斯達遭起訴，莫伊否認。", "阿莫伊斯達|莫伊=PER-Other", "阿莫伊斯達2+莫伊")]
    public void The_forms_of_one_person_are_one_entity(string condition, string text, string tagged, string expected)
    {
        var entities = NewsModelReading.Read(text, [], new FakeNewsModel(Roles(tagged))).Entities;
        Assert.Equal($"{condition}: {expected}", $"{condition}: {string.Join(" ", entities.Select(Written).Order(StringComparer.Ordinal))}");
    }

    [Fact]
    public void The_party_is_the_role_tagged_most_and_none_for_another_role()
    {
        var r = Read("王大明遭起訴。大明否認，王大明等三人交保。約翰到場。", Roles("王大明等|王大明|大明=PER-Other|約翰=PER-Other"));

        Assert.Equal([("王大明", NewsPartyRole.Suspect), ("約翰", (NewsPartyRole?)null)], r.Entities.Select(e => (e.Name, e.Party)));
    }

    [Fact]
    public void A_short_organisation_name_inside_one_longer_one_is_its_abbreviation()
    {
        var r = Read("大明公司負責人王大明遭搜索，大明公司與大明營造均遭調查，大明另有子公司。", Roles("大明公司=ORG-Suspect|大明營造=ORG-Other|大明=ORG-Other|王大明"));

        Assert.Equal([("王大明", false), ("大明公司", true), ("大明營造", true), ("大明", true)], r.Entities.Select(e => (e.Name, e.Organisation)));
        Assert.Equal(NewsPartyRole.Suspect, r.Entities[1].Party);
    }

    [Fact]
    public void The_profile_person_comes_first_then_by_mentions()
    {
        var r = Read("陳小華指稱陳小華與林志強受騙，林志強報案，林志強作證，王大明否認。", Roles("陳小華=PER-Victim|林志強=PER-Victim|王大明"));

        Assert.Equal([("王大明", true), ("林志強", false), ("陳小華", false)], r.Entities.Select(e => (e.Name, e.ProfileName)));
        Assert.Equal("ner:test ev:test", r.Version);
    }

    [Fact]
    public void The_one_tagged_person_whose_form_is_part_of_a_written_Profile_name_is_the_Profile_person()
    {
        var r = NewsModelReading.Read("陳小華遭逮捕。歐陽大明遭起訴。", ["歐陽大明", "歐陽小明"],
            new FakeNewsModel(Suspects("陳小華", "歐陽大"), ("歐陽大明", "起訴", "Indictment", 0.9f), ("陳小華", "逮捕", "Arrest", 0.9f)));

        var profile = r.Entities[0];
        Assert.Equal(("歐陽大明", true, NewsPartyRole.Suspect), (profile.Name, profile.ProfileName, profile.Party));
        Assert.Equal(["歐陽大"], profile.OtherForms);
        Assert.Equal([NewsEventType.Indictment], profile.Events.Select(v => v.Type));
    }

    [Theory]
    [InlineData("李明華遭逮捕。", "李明華", Suspect, "李明")]
    [InlineData("王大明遭逮捕。", "大明", Suspect, "王大明")]
    [InlineData("大明公司遭搜索。", "大明公司", "ORG-Suspect", "大明")]
    [InlineData("歐陽大遭逮捕。", "歐陽大", Suspect, "歐陽大明")]
    public void A_tagged_name_that_only_resembles_the_Profile_name_stays_as_it_is(string text, string tagged, string role, string profile)
    {
        var e = NewsModelReading.Read(text, [profile], new FakeNewsModel(new Dictionary<string, string> { [tagged] = role })).Entities.Single();

        Assert.Equal((tagged, false), (e.Name, e.ProfileName));
        Assert.Empty(e.OtherForms);
    }

    [Fact]
    public void With_two_tagged_persons_resembling_the_Profile_name_none_is_taken() =>
        Assert.DoesNotContain(NewsModelReading.Read("歐陽大遭逮捕。陽大明遭起訴。歐陽大明到案。", ["歐陽大明"], new FakeNewsModel(Suspects("歐陽大", "陽大明"))).Entities, e => e.ProfileName);
}
