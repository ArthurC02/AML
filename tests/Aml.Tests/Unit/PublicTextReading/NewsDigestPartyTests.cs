using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class NewsDigestPartyTests
{
    [Fact]
    public void A_role_word_says_the_party()
    {
        var d = Digest("被告王明涉嫌背信，檢察官陳志強起訴王明，證人林志明出庭，告訴人李小華到庭。");
        Assert.Equal([("王明", NewsPartyRole.Suspect), ("陳志強", NewsPartyRole.Official), ("林志明", NewsPartyRole.Witness), ("李小華", NewsPartyRole.Victim)],
            d.People.Select(p => (p.Name, p.Party!.Value)));
    }

    [Theory]
    [InlineData("法　官　張文華", "張文華:Official")]
    [InlineData("審判長法　官　張文華\n　　　法　官　李小華", "張文華:Official,李小華:Official")]
    [InlineData("公 訴 人 臺灣臺北地方檢察署檢　察　官 張文華", "張文華:Official")]
    [InlineData("書記官　張文華", "張文華:Official")]
    [InlineData("被　告　張文華　選任辯護人　李小華律師", "張文華:Suspect,李小華:Official")]
    [InlineData("被　告　張文華（選任辯護人　李小華）", "張文華:Suspect,李小華:Official")]
    [InlineData("書記官　張文華\n被告張文華犯詐欺罪。", "張文華:Suspect")]
    [InlineData("選任辯護人　李小華律師　張文華", "李小華:Official")]
    [InlineData("選任辯護人\n張文華", "")]
    [InlineData("本院書記官　張貼公告於法院", "")]
    public void A_heading_title_is_read_with_the_white_space_in_it_and_before_the_name(string news, string expected) =>
        Assert.Equal(expected, string.Join(",", Digest(news, "陳大同").People.Select(p => $"{p.Name}:{p.Party}")));

    [Theory]
    [InlineData("張文華遭起訴。選任辯護人　李小華律師　張文華到庭。", null)]
    [InlineData("張文華遭起訴。\n選任辯護人\n張文華", null)]
    [InlineData("張文華遭起訴。書記官　張文華", NewsPartyRole.Official)]
    public void A_name_found_elsewhere_takes_the_title_of_its_own_heading_only(string news, NewsPartyRole? party) =>
        Assert.Equal(party, Digest(news, "陳大同").People.Single(p => p.Name == "張文華").Party);

    [Theory]
    [InlineData("前法官張文華遭判處有期徒刑10年。", "前法官", null)]
    [InlineData("前主任檢察官張文華遭起訴。", "前主任檢察官", null)]
    [InlineData("前　書　記　官　張文華　遭起訴。", "前書記官", null)]
    [InlineData("前法官張文華到庭，法官張文華宣判。", "前法官,法官", NewsPartyRole.Official)]
    [InlineData("前法官張文華到庭，被告張文華遭起訴。", "前法官,被告", NewsPartyRole.Suspect)]
    [InlineData("前被告張文華到庭。", "前被告", NewsPartyRole.Suspect)]
    [InlineData("前告訴人張文華到庭。", "前告訴人", NewsPartyRole.Victim)]
    [InlineData("前證人張文華到庭。", "前證人", NewsPartyRole.Witness)]
    public void A_former_official_has_no_part_by_the_title(string news, string roles, NewsPartyRole? party)
    {
        var person = Assert.Single(Digest(news, "陳大同").People);
        Assert.Equal(("張文華", roles, party), (person.Name, string.Join(",", person.Roles), person.Party));
    }

    [Theory]
    [InlineData("書記官張文華到庭，被告王大明遭起訴。", "王大明")]
    [InlineData("被告王大明與前書記官張文華遭起訴。", "王大明,張文華")]
    public void A_former_official_can_be_an_actor_and_one_in_office_is_not(string news, string actors) =>
        Assert.Equal(actors, string.Join(",", Digest(news, "陳大同").Events.Select(e => e.Actor)));
}
