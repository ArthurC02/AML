using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class NewsDigestPeopleTests
{
    [Fact]
    public void A_profile_name_with_a_compatibility_ideograph_is_found_in_the_text()
    {
        var d = Digest("李小四涉嫌詐欺，李小四遭起訴。", "\U0000F9E1小四");
        Assert.Equal(("李小四", NewsMatch.ProfileName, 2), (Assert.Single(d.People).Name, d.People[0].Match, d.People[0].Mentions));
        var indictment = Assert.Single(d.Events, e => e.Type == NewsEventType.Indictment);
        Assert.Equal(("李小四", NewsMatch.ProfileName), (indictment.Actor, indictment.ActorMatch));
    }

    [Fact]
    public void An_event_of_another_named_person_is_theirs()
    {
        var d = Digest("王大明與李四涉詐欺，李四遭起訴。");
        Assert.Equal([("王大明", NewsMatch.ProfileName), ("李四", NewsMatch.OtherPerson)], d.People.Select(p => (p.Name, p.Match)));
        Assert.Equal(("李四", NewsMatch.OtherPerson), (Assert.Single(d.Events).Actor, d.Events[0].ActorMatch));
    }

    [Fact]
    public void A_role_before_a_name_is_kept_and_a_two_character_name_is_not_run_on()
    {
        var d = Digest("被告王明涉嫌背信，檢察官陳志強起訴王明，前立委林志明出庭作證。");
        Assert.Equal([("王明", "被告"), ("陳志強", "檢察官"), ("林志明", "前立委")],
            d.People.Select(p => (p.Name, Assert.Single(p.Roles))));
        Assert.All(d.People, p => Assert.Equal(NewsMatch.OtherPerson, p.Match));
        Assert.Equal("王明", Assert.Single(d.Events, e => e.Type == NewsEventType.Indictment).Actor);
    }

    [Fact]
    public void Anonymised_forms_are_one_person_and_a_shared_surname_is_marked()
    {
        var d = Digest("一名林姓男子遭羈押，林男坦承犯行。陳姓女子則獲不起訴。", "林志明");
        Assert.Equal([("林姓男子", NewsMatch.ProfileSurname, 2), ("陳姓女子", NewsMatch.OtherPerson, 1)],
            d.People.Select(p => (p.Name, p.Match, p.Mentions)));
        Assert.Equal([(NewsEventType.Detention, "林姓男子"), (NewsEventType.NonIndictment, "陳姓女子")], d.Events.Select(e => (e.Type, e.Actor)));
    }

    [Theory]
    [InlineData("被告Chang Wen-Huason涉嫌詐欺。", "Chang Wen-Hua|Chang", 1)]
    [InlineData("被告Chang Wen-hua涉嫌詐欺。Chang另案審理。", "Chang Wen-hua|Chang", 2)]
    public void The_profile_is_mentioned_where_the_one_mention_set_says(string text, string names, int mentions) =>
        Assert.Equal(mentions, Digest(text, names.Split('|')).People.Where(p => p.Match == NewsMatch.ProfileName).Sum(p => p.Mentions));

    [Fact]
    public void A_name_that_only_starts_like_the_profile_name_is_another_person()
    {
        var d = Digest("被告王明涉嫌詐欺，遭起訴。王明華另案審理。", "王明華");
        Assert.Equal([("王明", NewsMatch.OtherPerson), ("王明華", NewsMatch.ProfileName)], d.People.Select(p => (p.Name, p.Match)).OrderBy(p => p.Item1));
        Assert.Equal(1, d.People.Single(p => p.Name == "王明").Mentions);
        Assert.Equal(("王明", NewsMatch.OtherPerson), (Assert.Single(d.Events).Actor, d.Events[0].ActorMatch));
    }

    [Theory]
    [InlineData("裁定許可羈押")]
    [InlineData("裁定童裝店以十萬元交保")]
    [InlineData("何時可交保仍未知")]
    [InlineData("将于被告羁押前讯问")]
    [InlineData("起訴任何人")]
    [InlineData("逮捕白手套")]
    public void An_everyday_word_in_a_names_place_before_a_decision_is_no_person(string clause) =>
        Assert.Equal(["王大明"], Digest($"被告王大明遭聲請羈押，{clause}。").People.Select(p => p.Name));

    [Theory]
    [InlineData("高層被約談。")]
    [InlineData("連嫌犯也被約談。")]
    public void Common_words_and_organisations_are_not_people(string news) =>
        Assert.Null(Assert.Single(Digest(news).Events).Actor);

    [Fact]
    public void A_bystander_is_named_and_never_the_actor()
    {
        var d = Digest("檢察官陳志強偵辦此案。");
        Assert.Equal(("陳志強", null), (Assert.Single(d.People).Name, Assert.Single(d.Events).Actor));
    }

    [Fact]
    public void An_actor_past_the_people_cap_keeps_their_summary_line()
    {
        var d = Digest(string.Concat("陳林黃張李王吳劉蔡楊許鄭謝郭洪曾邱廖賴周徐蘇葉莊呂江何蕭羅高潘簡朱鍾鐘游彭詹胡施沈余盧梁趙顏柯翁魏孫戴范方宋鄧杜傅侯曹薛丁卓阮".Distinct().Take(60).Select(s => $"{s}姓男子遭起訴。")));
        Assert.Equal(50, d.People.Count);
        Assert.Equal(60, d.Events.Count);
        Assert.Equal(60, d.Summary.Count(l => l.Contains("起訴[S2]", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("被告歐陽志明涉嫌詐欺遭起訴。", "歐陽志明")]
    [InlineData("被告約翰·史密斯遭起訴。", "約翰·史密斯")]
    [InlineData("小美（化名）遭起訴。", "小美")]
    [InlineData("少年A遭起訴。", "少年A")]
    [InlineData("〔記者丙／台北報導〕張文華涉嫌詐欺遭起訴。", "張文華")]
    public void Compound_dotted_pseudonymous_and_lettered_names_are_people(string news, string name)
    {
        var d = Digest(news);
        Assert.Contains(name, d.People.Select(p => p.Name));
        Assert.Equal(name, Assert.Single(d.Events, e => e.Type == NewsEventType.Indictment).Actor);
    }

    [Theory]
    [InlineData("王品集團遭裁罰。")]
    [InlineData("金融帳戶遭凍結。")]
    [InlineData("【記者丙／台北報導】金融帳戶遭凍結。")]
    public void An_organisation_is_not_a_person(string news)
    {
        var d = Digest(news);
        Assert.Empty(d.People);
        Assert.Null(Assert.Single(d.Events).Actor);
    }

    [Fact]
    public void An_anonymised_form_is_the_one_full_name_of_its_surname()
    {
        var d = Digest("王大明涉嫌詐欺。王男昨遭羈押。");
        var person = Assert.Single(d.People);
        Assert.Equal(("王大明", NewsMatch.ProfileName, 2), (person.Name, person.Match, person.Mentions));
        Assert.Equal(("王大明", NewsMatch.ProfileName), (d.Events[0].Actor, d.Events[0].ActorMatch));
    }

    [Fact]
    public void An_anonymised_form_with_two_full_names_of_its_surname_stays_apart()
    {
        var d = Digest("被告王大明與被告王小華涉詐欺，王男遭起訴。");
        Assert.Equal(["王大明", "王男", "王小華"], d.People.Select(p => p.Name));
        Assert.Equal(NewsMatch.ProfileSurname, d.People[1].Match);
    }

    [Theory]
    [InlineData("王大明", "王大明涉詐欺。王男與王女到案，王男遭羈押，王女獲准交保。", "王大明|王男|王女", "")]
    [InlineData("王男", "王男與王女涉詐欺到案，王男遭羈押，王女獲准交保。", "王男|王女", "Detention")]
    [InlineData("王女", "王男與王女涉詐欺到案，王女獲准交保，王男遭羈押。", "王女|王男", "Bail")]
    [InlineData("王男", "王男与王女涉诈欺到案，王女获准交保，王男遭羁押。", "王男|王女", "Detention")]
    [InlineData("王某甲", "王某甲與王某乙到案，王某乙遭起訴。", "王某甲|王某乙", "")]
    [InlineData("王大明", "王某1與王某2到案，王某2遭起訴。", "王某1|王某2", "")]
    public void Same_surname_forms_that_tell_people_apart_are_different_people_and_none_takes_the_other_s_event(string profile, string text, string people, string own)
    {
        var d = Digest(text, profile);

        Assert.Equal(people.Split('|').Order(StringComparer.Ordinal), d.People.Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(own, string.Join('|', d.Events.Where(e => e.ActorMatch == NewsMatch.ProfileName).Select(e => e.Type)));
    }

    [Theory]
    [InlineData("王大明涉詐欺。王男到案，王姓男子昨遭羈押。")]
    [InlineData("王大明涉詐欺。王嫌到案，王男昨遭羈押。")]
    [InlineData("王大明涉詐欺。王姓男子5日遭羈押，王某2日後遭起訴。")]
    public void Forms_that_agree_still_are_the_one_full_name(string text)
    {
        var d = Digest(text, "王大明");

        Assert.Equal("王大明", Assert.Single(d.People).Name);
        Assert.Contains(d.Events, e => e is { Type: NewsEventType.Detention, ActorMatch: NewsMatch.ProfileName });
    }
}
