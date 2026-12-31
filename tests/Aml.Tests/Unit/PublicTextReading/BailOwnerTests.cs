using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class BailOwnerTests
{
    private const string Asked = "A Detention Requested |", Arrested = Asked + "B Arrest Stated |", Inquired = Asked + " Investigation Stated |";

    [Theory]
    [InlineData("被告A遭聲請羈押，法院裁定當庭以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，法院裁定当庭以十万元交保。", Asked + "A Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院裁定仍以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院裁定改以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院得以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院應以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院裁定被告B當庭以十萬元交保。", Asked + "B Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，法院裁定被告B当庭以十万元交保。", Asked + "B Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，法院裁定被告B以十萬元交保。", Asked + "B Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院裁定另一名被告當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押。法院裁定當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    public void Bail_after_a_request_goes_to_its_person_unless_the_sentence_names_or_means_another(string news, string expected) => Reads(news, expected);

    [Theory]
    [InlineData("被告A遭聲請羈押，另案法院裁定當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，另案，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，另案，法院裁定当庭以十万元交保。", Asked + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，在另案中，法院裁定當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，在另一案中，法院裁定当庭以十万元交保。", Asked + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，至於另案，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，但另案，法院裁定當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院裁定當庭以十萬元交保，另案仍在偵辦。", Asked + "A Bail Stated 十萬元| Investigation Stated ")]
    [InlineData("被告A遭聲請羈押，至於檢方偵辦另案，法院裁定當庭以十萬元交保。", Inquired + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，至於檢方偵辦的另案，法院裁定以十萬元交保。", Inquired + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，至于地检署侦办的另案，法院裁定当庭以十万元交保。", Inquired + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押後檢方偵辦另案，法院裁定以十萬元交保。", Asked + "A Investigation Requested | Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，至於臺灣臺北地方法院目前審理的另一案，法院裁定當庭以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押後另案部分，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，至於檢方偵辦的本案，法院裁定當庭以十萬元交保。", Inquired + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，至於地院審理的本案，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A因另案在押，遭聲請羈押，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，另一個案子，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，至于别的案件，法院裁定当庭以十万元交保。", Asked + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，另涉詐欺案，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押後另案部分法院裁定以十萬元交保。", "A Detention Requested 十萬元| Bail Requested 十萬元")]
    [InlineData("被告A遭聲請羈押後其他案件部分法院裁定以十萬元交保。", "A Detention Requested 十萬元| Bail Requested 十萬元")]
    [InlineData("被告A遭聲請羈押後法院裁定以十萬元交保。", "A Detention Requested 十萬元|A Bail Requested 十萬元")]
    [InlineData("被告A遭聲請羈押，到案說明後，法院裁定以十萬元交保。", Asked + " Questioning Stated |A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，全案經審理，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，另案被告B以十萬元交保。", Asked + "B Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，另案被告B到庭，法院裁定被告A以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B涉及吸金案，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，另犯案，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("檢方聲請羈押被告A後另案部分法院裁定以十萬元交保。", "A Detention Requested 十萬元| Bail Requested 十萬元")]
    [InlineData("檢方聲請羈押被告A後本案部分法院裁定以十萬元交保。", "A Detention Requested 十萬元|A Bail Requested 十萬元")]
    [InlineData("檢方声请羁押被告A後另案法院裁定被告B以十万元交保。", "A Detention Requested 十万元|B Bail Requested 十万元")]
    [InlineData("被告A遭聲請羈押，至於另一樁詐騙，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，至于另一起诈骗，法院裁定以十万元交保。", Asked + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，本案另一場庭訊後，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，先前的詐騙風波，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B到庭，法院裁定以十萬元交保。", Asked + " Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告A繳納保證金，獲准以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A涉嫌詐欺，至於另一樁詐騙，法院裁定以十萬元交保。", " Bail Stated 十萬元")]
    [InlineData("被告A涉嫌詐欺，法院裁定以十萬元交保。", "A Bail Stated 十萬元")]
    public void Bail_after_another_case_is_nobodys(string news, string expected) => Reads(news, expected);

    [Theory]
    [InlineData("被告A遭聲請羈押，法院訊問後裁定以十萬元交保。", Asked + " Questioning Stated 十萬元|A Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，法院昨晚裁定以十万元交保。", Asked + "A Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，法院開庭審理後裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院考量犯後態度，裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法官認為無逃亡之虞，裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，至于法院审理的本案，法院裁定以十万元交保。", Asked + "A Bail Stated 十万元")]
    [InlineData("被告A遭声请羁押，至于检方侦办的本案，法院裁定当庭以十万元交保。", Asked + " Investigation Stated |A Bail Stated 十万元")]
    [InlineData("被告A遭声请羁押，至于地院审理的本案，法院裁定以十万元交保。", Asked + "A Bail Stated 十万元")]
    [InlineData("被告A遭声请羁押，至于法院审理的另案，法院裁定当庭以十万元交保。", Asked + " Bail Stated 十万元")]
    [InlineData("被告A涉詐欺案，法院裁定以十萬元交保。", "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，至於偵辦部分，法院裁定以十萬元交保。", Asked + " Investigation Stated | Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，法院訊問後得以十萬元交保。", Asked + " Questioning Stated 十萬元| Bail Stated 十萬元")]
    public void Bail_keeps_its_person_through_the_courts_own_course(string news, string expected) => Reads(news, expected);

    [Theory]
    [InlineData("檢方聲請羈押被告A，另聲請羈押被告B，法院裁定當庭以十萬元交保。", Asked + "B Detention Requested | Bail Stated 十萬元")]
    [InlineData("檢方聲請羈押被告A，另聲請羈押被告B，經法院裁定以十萬元交保。", Asked + "B Detention Requested | Bail Stated 十萬元")]
    [InlineData("檢方聲請羈押被告A，另聲請羈押被告B，隨後法院裁定以十萬元交保。", Asked + "B Detention Requested | Bail Stated 十萬元")]
    [InlineData("檢方聲請羈押被告A，另聲請羈押被告B，當庭以十萬元交保。", Asked + "B Detention Requested | Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B遭逮捕，法院裁定當庭以十萬元交保。", Arrested + " Bail Stated 十萬元")]
    [InlineData("被告A遭声请羁押，被告B遭逮捕，法院裁定以十万元交保。", Arrested + " Bail Stated 十万元")]
    [InlineData("被告A遭聲請羈押，被告B遭逮捕，被告B遭起訴，法院裁定以十萬元交保。", Arrested + "B Indictment Stated | Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B遭逮捕，法院裁定被告A當庭以十萬元交保。", Arrested + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B遭逮捕，法院裁定被告B當庭以十萬元交保。", Arrested + "B Bail Stated 十萬元")]
    [InlineData("法院裁定羈押被告A，被告B不予羈押，以十萬元交保。", "A Detention Stated |B Detention Negated |B Bail Stated 十萬元")]
    [InlineData("被告A與被告B涉詐欺，檢方聲請羈押被告A，法院裁定以十萬元交保。", Asked + "A Bail Stated 十萬元")]
    [InlineData("警方搜索公司，檢方聲請羈押被告A，法院裁定以十萬元交保。", " Search Stated |" + Asked + "A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，警方搜索住處，法院裁定以十萬元交保。", Asked + " Search Stated |A Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，警方搜索住處，被告B遭逮捕，法院裁定以十萬元交保。", Asked + " Search Stated |B Arrest Stated | Bail Stated 十萬元")]
    [InlineData("被告A遭聲請羈押，被告B遭逮捕，警方搜索住處，法院裁定以十萬元交保。", Arrested + " Search Stated | Bail Stated 十萬元")]
    public void Bail_without_a_name_is_nobodys_after_the_steps_of_two_persons(string news, string expected) => Reads(news, expected);

    [Theory]
    [InlineData("被告A以帮他人办理取保候审为由诈骗受害人。", "")]
    [InlineData("被告A以可代办取保候审为由收取费用。", "")]
    [InlineData("被告A以幫他人辦理交保為由詐騙被害人。", "")]
    [InlineData("被告A谎称能帮他人办理取保候审，骗取十万元。", "")]
    [InlineData("被告A以幫他人辦理取保候審、判緩刑為由詐騙受害人。", "")]
    [InlineData("被告A以幫他人辦理取保候審和判緩刑為由詐騙受害人。", "")]
    [InlineData("被告A以帮他人办理取保候审、判缓刑为由诈骗受害人。", "")]
    [InlineData("被告A以幫他人辦理判緩刑、假釋及取保候審等手續為由詐騙受害人。", "")]
    [InlineData("被告A謊稱能幫他人辦理取保候審、判緩刑，騙取十萬元。", "")]
    [InlineData("被告A謊稱能幫他人辦理取保候審後遭法院羈押。", "A Detention Stated ")]
    [InlineData("被告A以幫他人辦理取保候審、判緩刑為由詐騙受害人，法院裁定被告B以十萬元交保。", "B Bail Stated 十萬元")]
    [InlineData("被告A以幫他人辦理取保候審、判緩刑為由詐騙受害人，遭法院羈押。", "A Detention Stated ")]
    [InlineData("家屬為被告A辦理交保。", "A Bail Stated ")]
    [InlineData("家屬為被告A辦理交保並以健康為由請假。", "A Bail Stated ")]
    [InlineData("被告A謊稱幫他人辦理交保，法院裁定羈押被告B。", "B Detention Stated ")]
    [InlineData("家屬以已為被告A辦理交保為由請假。", "A Bail Stated ")]
    [InlineData("被告A獲律師協助辦理交保，被告B遭羈押。", " Bail Stated |B Detention Stated ")]
    [InlineData("被告A以幫他人辦理交保為由詐騙被害人，被告B遭逮捕。", "B Arrest Stated ")]
    [InlineData("被告A以帮他人办理取保候审为由诈骗受害人。被告B被依法取保候审。", "B Bail Stated ")]
    [InlineData("被告A以帮他人办理取保候审为由诈骗受害人。被告A被依法取保候审。", "A Bail Stated ")]
    [InlineData("被告A以幫他人辦理交保為由詐騙被害人，法院裁定被告A以十萬元交保。", "A Bail Stated 十萬元")]
    [InlineData("被告A因涉嫌诈骗被取保候审。", "A Bail Stated ")]
    [InlineData("被告A謊稱代辦貸款被依法取保候審。", "A Bail Stated ")]
    [InlineData("法院裁定被告A以十萬元交保。", "A Bail Stated 十萬元")]
    public void Bail_offered_as_a_pretext_is_no_event_and_a_real_one_beside_it_stays(string news, string expected) => Reads(news, expected);

    [Theory]
    [InlineData("")]
    [InlineData("王大明")]
    [InlineData("陳明")]
    public void Bail_of_a_person_named_without_a_role_is_never_the_one_detained_before(string profile) =>
        Assert.Equal(["王大明", profile == "陳明" ? profile : null], Digest("法院裁定羈押被告王大明，裁定陳明當庭以十萬元交保。", profile).Events.Select(e => e.Actor));

    [Theory]
    [InlineData("陳明")]
    [InlineData("歐陽明")]
    public void A_name_before_in_court_is_whole(string name)
    {
        foreach (var profile in new[] { "", name })
            Assert.Equal([name], Digest($"法院裁定被告{name}當庭以十萬元交保。", profile).Events.Select(e => e.Actor));
    }

    [Theory]
    [InlineData("被告N遭聲請羈押，法院裁定當庭以十萬元交保。")]
    [InlineData("被告N遭声请羁押，法院裁定以十万元交保。")]
    [InlineData("法院裁定被告N庭訊後以十萬元交保。")]
    public void A_name_that_ends_in_the_first_character_of_in_court_is_never_the_shorter_Profile(string news)
    {
        foreach (var (name, shorter) in new[] { ("陳亞當", "陳亞"), ("王亞當", "王亞") })
        {
            Assert.DoesNotContain(Digest(news.Replace("N", name), shorter).Events, e => e.Actor == shorter || e.ActorMatch == NewsMatch.ProfileName);
            Assert.DoesNotContain(Digest(news.Replace("N", name), "李志明").People, p => p.Name == shorter);
            Assert.All(Digest(news.Replace("N", name), name).Events, e => Assert.Equal(name, e.Actor));
        }
    }

    [Theory]
    [InlineData("被告王大明遭聲請羈押，至於法院審理的另案，法院裁定以十萬元交保")]
    [InlineData("被告王大明遭声请羁押，至于法院审理的另案，法院裁定以十万元交保")]
    public void A_bail_left_to_nobody_says_so_and_keeps_its_quote(string news)
    {
        foreach (var profile in new[] { "", "王大明" })
        {
            var bail = Digest(news + "。", profile).Events[^1];
            Assert.Equal((null, NewsActorBlank.Unresolved, news), (bail.Actor, bail.ActorBlank, bail.Quote));
        }
    }

    private static void Reads(string news, string expected)
    {
        foreach (var named in Named([("王大明", "陳小華"), ("陳小華", "王大明"), ("王大明", "陳明")], news, expected))
            Assert.Equal(named.Expected, string.Join("|", Digest(named.News, named.Profile).Events.Select(Row)));
    }
}
