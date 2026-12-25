using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The news digest on made-up news: people, roles, events with their slots, and the fixed-pattern summary. Every offence
/// category in the catalog: Unit/Cases/NewsDigestCatalogTests.
/// </summary>
[Unit(typeof(NewsDigest))]
public class NewsDigestTests
{
    [Fact]
    public void No_news_has_no_digest() => Assert.Null(NewsDigests.Build(null, ["王大明"], "S1"));

    [Fact]
    public void Reads_the_profile_person_events_and_slots_into_a_cited_summary()
    {
        var d = Digest("臺北地檢署偵辦王大明涉嫌詐欺、洗錢案，王大明於2026年5月6日遭起訴，涉案金額新台幣300萬元。");

        var person = Assert.Single(d.People);
        Assert.Equal(("王大明", NewsMatch.ProfileName, 2), (person.Name, person.Match, person.Mentions));
        Assert.Equal([NewsEventType.Investigation, NewsEventType.Indictment], d.Events.Select(e => e.Type));
        var indictment = d.Events[1];
        Assert.Equal((NewsCertainty.Stated, "王大明", NewsMatch.ProfileName, "2026年5月6日", "臺北地檢署", "新台幣300萬元"),
            (indictment.Certainty, indictment.Actor, indictment.ActorMatch, indictment.Date, indictment.Agency, indictment.Amount));
        Assert.Equal(["詐欺", "洗錢"], indictment.Offences);
        Assert.Null(d.Events[0].Date); // the indictment's date is not the investigation's
        Assert.Equal(
        [
            "某報報導「測試新聞」[S2]。",
            "報導人物：王大明（名單人物）。",
            "王大明：臺北地檢署偵辦或調查（詐欺、洗錢；新台幣300萬元）；2026-05-06 臺北地檢署起訴（詐欺、洗錢；新台幣300萬元）[S2]。",
        ], d.Summary);
    }

    // The Profile's name is searched as its reading fold: 李 written as the compatibility ideograph U+F9E1 meets the text's 李.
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
        var d = Digest("被告王明涉嫌背信，檢察官陳志強起訴王明，前立委林大同出庭作證。");
        Assert.Equal([("王明", "被告"), ("陳志強", "檢察官"), ("林大同", "前立委")],
            d.People.Select(p => (p.Name, Assert.Single(p.Roles))));
        Assert.All(d.People, p => Assert.Equal(NewsMatch.OtherPerson, p.Match)); // 王明 is not 王大明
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

    // A ruling that can still be appealed is not an appeal; one that was appealed is.
    [Theory]
    [InlineData("臺北地院判王大明有期徒刑五年，可上訴。", false)]
    [InlineData("王大明遭判處有期徒刑3年，全案仍可上訴。", false)]
    [InlineData("王大明遭判處有期徒刑3年，得上訴。", false)]
    [InlineData("王大明遭判處有期徒刑3年，可提起上訴。", false)]
    [InlineData("法院裁定王大明羈押，得抗告。", false)]
    [InlineData("王大明遭判處有期徒刑3年，可上訴，王大明已提起上訴。", true)]
    [InlineData("王大明不服判決上訴。", true)]
    public void An_appealable_ruling_is_not_an_appeal(string news, bool appeal) =>
        Assert.Equal(appeal, Digest(news).Events.Any(e => e.Type == NewsEventType.Appeal));

    [Theory]
    [InlineData("王大明尚未被起訴。", NewsEventType.Indictment, NewsCertainty.Negated)]
    [InlineData("王大明恐遭起訴。", NewsEventType.Indictment, NewsCertainty.Hedged)]
    [InlineData("檢方向法院聲請羈押王大明。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("檢方聲請羈押王大明獲准。", NewsEventType.Detention, NewsCertainty.Stated)]
    [InlineData("檢方聲請法院准予羈押王大明。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("法院尚未裁准檢方羈押王大明的聲請。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("檢方聲請羈押王大明遭駁回。", NewsEventType.Detention, NewsCertainty.Negated)]
    [InlineData("王大明遭拘提到案。", NewsEventType.Arrest, NewsCertainty.Stated)]
    [InlineData("王大明是否遭起訴仍未定。", NewsEventType.Indictment, NewsCertainty.Hedged)]
    [InlineData("檢方不排除王大明遭羈押。", NewsEventType.Detention, NewsCertainty.Hedged)]
    [InlineData("一旦罪證確鑿，王大明即遭羈押。", NewsEventType.Detention, NewsCertainty.Hedged)]
    [InlineData("若無意外，但王大明已遭羈押。", NewsEventType.Detention, NewsCertainty.Stated)]
    [InlineData("檢方對王大明提起公訴。", NewsEventType.Indictment, NewsCertainty.Stated)]
    [InlineData("王大明遭金管會裁罰。", NewsEventType.RegulatoryPenalty, NewsCertainty.Stated)]
    [InlineData("王大明遭判處有期徒刑1年，得易科罰金。", NewsEventType.Conviction, NewsCertainty.Stated)]
    [InlineData("法院裁定王大明停止羈押。", NewsEventType.Bail, NewsCertainty.Stated)]
    [InlineData("王大明遭查扣名下帳戶。", NewsEventType.AssetRestraint, NewsCertainty.Stated)]
    [InlineData("王大明提起上訴。", NewsEventType.Appeal, NewsCertainty.Stated)]
    [InlineData("王大明從泰國遭遣返。", NewsEventType.Extradition, NewsCertainty.Stated)]
    [InlineData("假如王大明遭起訴，將面臨重刑。", NewsEventType.Indictment, NewsCertainty.Hedged)]
    [InlineData("法院裁定王大明不予羈押。", NewsEventType.Detention, NewsCertainty.Negated)]
    [InlineData("法院駁回檢方羈押王大明的聲請。", NewsEventType.Detention, NewsCertainty.Negated)]
    [InlineData("王大明全案不得上訴。", NewsEventType.Appeal, NewsCertainty.Negated)]
    [InlineData("王大明的帳戶遭凍結。", NewsEventType.AssetRestraint, NewsCertainty.Stated)]
    public void Negation_hedging_and_requests_are_kept_apart(string news, NewsEventType type, NewsCertainty certainty)
    {
        var e = Assert.Single(Digest(news).Events, e => e.Type == type);
        Assert.Equal((certainty, "王大明"), (e.Certainty, e.Actor));
    }

    [Fact]
    public void Quoted_speech_holds_no_event_but_names_still_count()
    {
        var d = Digest("王大明說：「我從來沒有被起訴，也沒有被羈押」。");
        Assert.Empty(d.Events);
        Assert.Equal("王大明", Assert.Single(d.People).Name);
        Assert.Equal("報導中未讀到偵查、起訴、判決等事件。", d.Summary[^1]);
    }

    [Fact]
    public void A_conviction_carries_its_penalty_and_a_pronoun_its_person()
    {
        var d = Digest("王大明涉嫌洗錢。他一審被判處有期徒刑3年6月。");
        var conviction = Assert.Single(d.Events, e => e.Type == NewsEventType.Conviction);
        Assert.Equal(("王大明", "有期徒刑3年6月"), (conviction.Actor, conviction.Penalty));
        Assert.Empty(conviction.Offences); // offences are read from the event's own sentence
    }

    [Fact]
    public void An_event_with_nobody_named_says_so()
    {
        var d = Digest("警方昨（6）日搜索公司，帶回帳冊。");
        var search = Assert.Single(d.Events);
        Assert.Equal((NewsEventType.Search, null, "昨（6）日"), (search.Type, search.Actor, search.Date));
        Assert.Equal("未指明對象：昨（6）日 搜索[S2]。", d.Summary[^1]);
    }

    // The Profile's mentions are the one mention set: a non-mention silences nothing; of overlapping mentions the longer.
    [Theory]
    [InlineData("被告Chang Wen-Huason涉嫌詐欺。", "Chang Wen-Hua|Chang", 1)]
    [InlineData("被告Chang Wen-hua涉嫌詐欺。Chang另案審理。", "Chang Wen|Wen-hua", 1)]
    [InlineData("被告Chang Wen-hua涉嫌詐欺。Chang另案審理。", "Chang Wen-hua|Chang", 2)]
    public void The_profile_is_mentioned_where_the_one_mention_set_says(string text, string names, int mentions) =>
        Assert.Equal(mentions, Digest(text, names.Split('|')).People.Where(p => p.Match == NewsMatch.ProfileName).Sum(p => p.Mentions));

    [Fact]
    public void A_name_that_only_starts_like_the_profile_name_is_another_person()
    {
        var d = Digest("被告王明涉嫌詐欺，遭起訴。王明華另案審理。", "王明華");
        Assert.Equal([("王明", NewsMatch.OtherPerson), ("王明華", NewsMatch.ProfileName)], d.People.Select(p => (p.Name, p.Match)).OrderBy(p => p.Item1));
        Assert.Equal(1, d.People.Single(p => p.Name == "王明").Mentions); // not also inside 王明華
        Assert.Equal(("王明", NewsMatch.OtherPerson), (Assert.Single(d.Events).Actor, d.Events[0].ActorMatch));
    }

    [Theory]
    [InlineData("高層被約談。")]
    [InlineData("林務局被調查。")]
    [InlineData("許多人被搜索。")]
    [InlineData("連嫌犯也被約談。")]
    public void Common_words_and_organisations_are_not_people(string news) =>
        Assert.Null(Assert.Single(Digest(news).Events).Actor);

    [Fact]
    public void A_bystander_is_the_actor_only_when_nobody_else_is_named()
    {
        var d = Digest("檢察官陳志強偵辦此案。");
        Assert.Equal("陳志強", Assert.Single(d.Events).Actor);
    }

    [Fact]
    public void An_actor_past_the_people_cap_keeps_their_summary_line()
    {
        // 60 anonymised people (one per surname); only 50 are listed.
        var d = Digest(string.Concat("陳林黃張李王吳劉蔡楊許鄭謝郭洪曾邱廖賴周徐蘇葉莊呂江何蕭羅高潘簡朱鍾鐘游彭詹胡施沈余盧梁趙顏柯翁魏孫戴范方宋鄧杜傅侯曹薛丁卓阮".Distinct().Take(60).Select(s => $"{s}姓男子遭起訴。")));
        Assert.Equal(50, d.People.Count);
        Assert.Equal(60, d.Events.Count);
        Assert.Equal(60, d.Summary.Count(l => l.Contains("起訴[S2]", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_quote_is_cut_at_200_characters_without_splitting_a_surrogate_pair()
    {
        var d = Digest(new string('甲', 199) + "𠀀" + "遭起訴。");
        Assert.Equal(new string('甲', 199) + "…", Assert.Single(d.Events).Quote);
    }

    [Theory]
    [InlineData("被告歐陽志明涉嫌詐欺遭起訴。", "歐陽志明")]
    [InlineData("被告約翰·史密斯遭起訴。", "約翰·史密斯")]
    [InlineData("小美（化名）遭起訴。", "小美")]
    [InlineData("少年A遭起訴。", "少年A")]
    [InlineData("〔記者丙／台北報導〕張文華涉嫌詐欺遭起訴。", "張文華")] // a dateline's closing bracket opens the lead's clause
    [InlineData("【記者丙／台北報導】張文華涉嫌詐欺遭起訴。", "張文華")]
    public void Compound_dotted_pseudonymous_and_lettered_names_are_people(string news, string name)
    {
        var d = Digest(news);
        Assert.Contains(name, d.People.Select(p => p.Name));
        Assert.Equal(name, Assert.Single(d.Events, e => e.Type == NewsEventType.Indictment).Actor);
    }

    [Theory]
    [InlineData("王品集團遭裁罰。")]
    [InlineData("林口分局被搜索。")]
    [InlineData("金融帳戶遭凍結。")]
    [InlineData("田產遭查封。")]
    [InlineData("【記者丙／台北報導】金融帳戶遭凍結。")] // a dateline opens the clause, but what follows it must still be a name
    [InlineData("【獨家】田產遭查封。")]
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

    [Fact]
    public void A_role_word_says_the_party()
    {
        var d = Digest("被告王明涉嫌背信，檢察官陳志強起訴王明，證人林大同出庭，告訴人李小華到庭。");
        Assert.Equal([("王明", NewsParty.Suspect), ("陳志強", NewsParty.Official), ("林大同", NewsParty.Witness), ("李小華", NewsParty.Victim)],
            d.People.Select(p => (p.Name, p.Party!.Value)));
    }

    // A judgment's heading and signature lines: a title written with spaces, and never the next name's title for the name before it.
    [Theory]
    [InlineData("法　官　張文華", "張文華:Official")]
    [InlineData("審判長法　官　張文華\n　　　法　官　李小華", "張文華:Official,李小華:Official")]
    [InlineData("公 訴 人 臺灣臺北地方檢察署檢　察　官 張文華", "張文華:Official")]
    [InlineData("書記官　張文華", "張文華:Official")]
    [InlineData("書記官張文華", "張文華:Official")]
    [InlineData("選任辯護人　李小華律師", "李小華:Official")]
    [InlineData("被　告　張文華", "張文華:Suspect")]
    [InlineData("被　告　張文華　選任辯護人　李小華律師", "張文華:Suspect,李小華:Official")]
    [InlineData("被　告　張文華（選任辯護人　李小華）", "張文華:Suspect,李小華:Official")]
    [InlineData("選任辯護人　李小華律師\n被　告　張文華", "李小華:Official,張文華:Suspect")]
    [InlineData("書記官　張文華\n被告張文華犯詐欺罪。", "張文華:Suspect")]        // a suspect's word on any mention wins
    [InlineData("選任辯護人　李小華律師　張文華", "李小華:Official")]          // 律師 is the name's before it
    [InlineData("選任辯護人\n張文華", "")]                                    // a title of another line
    [InlineData("本院書記官　張貼公告於法院", "")]                             // prose after the title is no name
    public void A_heading_title_is_read_with_the_white_space_in_it_and_before_the_name(string news, string expected) =>
        Assert.Equal(expected, string.Join(",", Digest(news, "陳大同").People.Select(p => $"{p.Name}:{p.Party}")));

    [Theory]
    [InlineData("張文華遭起訴。選任辯護人　李小華律師　張文華到庭。", null)]
    [InlineData("張文華遭起訴。\n選任辯護人\n張文華", null)]
    [InlineData("張文華遭起訴。書記官　張文華", NewsParty.Official)]
    public void A_name_found_elsewhere_takes_the_title_of_its_own_heading_only(string news, NewsParty? party) =>
        Assert.Equal(party, Digest(news, "陳大同").People.Single(p => p.Name == "張文華").Party);

    // 前 takes an official's title out of the matter reported; a suspect's, a victim's and a witness's word mean the same after it.
    [Theory]
    [InlineData("前法官張文華遭判處有期徒刑10年。", "前法官", null)]
    [InlineData("前律師張文華遭判處有期徒刑10年。", "前律師", null)]
    [InlineData("前主任檢察官張文華遭起訴。", "前主任檢察官", null)]
    [InlineData("前　書　記　官　張文華　遭起訴。", "前書記官", null)]
    [InlineData("前法官張文華到庭，法官張文華宣判。", "前法官,法官", NewsParty.Official)]
    [InlineData("前法官張文華到庭，被告張文華遭起訴。", "前法官,被告", NewsParty.Suspect)]
    [InlineData("前被告張文華到庭。", "前被告", NewsParty.Suspect)]
    [InlineData("前告訴人張文華到庭。", "前告訴人", NewsParty.Victim)]
    [InlineData("前證人張文華到庭。", "前證人", NewsParty.Witness)]
    public void A_former_official_has_no_part_by_the_title(string news, string roles, NewsParty? party)
    {
        var person = Assert.Single(Digest(news, "陳大同").People);
        Assert.Equal(("張文華", roles, party), (person.Name, string.Join(",", person.Roles), person.Party));
    }

    [Theory]
    [InlineData("被告王大明與書記官張文華到庭後遭起訴。", "王大明")]
    [InlineData("被告王大明與前書記官張文華遭起訴。", "張文華")]
    public void An_official_but_no_former_one_is_the_actor_only_when_nobody_else_is(string news, string actor) =>
        Assert.Equal(actor, Assert.Single(Digest(news, "陳大同").Events).Actor);

    [Theory]
    [InlineData("據了解，王大明已遭約談。", NewsSource.UnnamedSource)]
    [InlineData("判決指出，王大明判處有期徒刑2年。", NewsSource.Court)]
    [InlineData("檢方調查，王大明遭約談。", NewsSource.Investigators)]
    [InlineData("王大明否認遭約談。", NewsSource.Defence)]
    [InlineData("據了解，案情複雜，但王大明已遭約談。", NewsSource.Media)]
    [InlineData("王大明遭約談。", NewsSource.Media)]
    [InlineData("王大明否認犯行，法院仍依詐欺罪判處有期徒刑2年。", NewsSource.Media)]
    public void Whose_claim_an_event_is_comes_from_the_cue_before_it(string news, NewsSource source) =>
        Assert.Equal(source, Digest(news).Events[^1].Source);

    [Theory]
    [InlineData("王大明昨（6）日遭起訴。", "2026-05-06")]
    [InlineData("王大明昨天遭起訴。", "2026-05-06")]
    [InlineData("王大明於3日遭起訴。", "2026-05-03")]
    [InlineData("王大明於12日遭起訴。", "2026-04-12")]
    [InlineData("王大明於12月3日遭起訴。", "2025-12-03")]
    [InlineData("王大明於113年5月6日遭起訴。", "2024-05-06")]
    [InlineData("王大明於１１３年５月６日遭起訴。", "2024-05-06")] // full-width digits read as half-width
    [InlineData("王大明於١١٣年٥月٦日遭起訴。", null)]             // digits of another script are no date
    [InlineData("王大明於٦日遭起訴。", null)]
    [InlineData("王大明去年遭起訴。", "2025")]
    [InlineData("王大明日前遭起訴。", null)]
    [InlineData("王大明判處有期徒刑3年6月。", null)]
    [InlineData("王大明判處有期徒刑10年6月。", null)]
    [InlineData("王大明遭羈押2月。", null)]
    public void A_date_is_resolved_against_the_publication_date(string news, string? date)
    {
        var d = NewsDigests.Build(new NewsItem(new("1"), "d1", "測試新聞", "某報", new PartialDate(2026, 5, 7), news), ["王大明"], "S2")!;
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    // Without a publication date a written year more than one after the analysis date's is taken as misread; without
    // either it is taken as written. Never the machine's clock: 2031 lies years from the year this runs in. A year no date
    // can hold (民國9999年 is 11910) is no date on any path.
    [Theory]
    [InlineData("2030年5月6日", "2031-06-01", "2030-05-06")]
    [InlineData("2030年5月6日", "2028-06-01", null)]
    [InlineData("2030年5月6日", null, "2030-05-06")]
    [InlineData("民國9999年1月1日", null, null)]
    public void Without_a_publication_date_a_written_year_is_bounded_by_the_analysis_date(string written, string? asOf, string? date)
    {
        var d = NewsDigests.Build(new NewsItem(new("1"), "d1", "測試新聞", "某報", null, $"王大明於{written}遭起訴。"), ["王大明"], "S2",
            asOf: asOf is null ? null : DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture))!;
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    [Theory]
    [InlineData(2025, 3, 1, "王大明昨（28）日遭起訴。", "2025-02-28")]
    [InlineData(2025, 3, 1, "王大明於31日遭起訴。", "2025-01-31")]
    [InlineData(2025, 3, 2, "王大明於2月29日遭起訴。", "2024-02-29")]
    [InlineData(2026, 1, 1, "王大明昨天遭起訴。", "2025-12-31")]
    public void A_date_at_a_month_or_year_edge_is_the_latest_that_exists(int year, int month, int day, string news, string date)
    {
        var d = NewsDigests.Build(new NewsItem(new("1"), "d1", "測試新聞", "某報", new PartialDate(year, month, day), news), ["王大明"], "S2")!;
        Assert.Equal(date, Assert.Single(d.Events).DateValue?.ToString());
    }

    [Fact]
    public void Dated_events_of_one_person_are_told_in_date_order()
    {
        var d = NewsDigests.Build(new NewsItem(new("1"), "d1", "測試新聞", "某報", new PartialDate(2026, 5, 7),
            "王大明於5月6日遭起訴。王大明於3月2日遭羈押。"), ["王大明"], "S2")!;
        Assert.Equal("王大明：2026-03-02 羈押；2026-05-06 起訴[S2]。", d.Summary[^1]);
    }

    [Fact]
    public void Offences_carry_risk_categories_and_slots_their_request_and_finality()
    {
        var d = Digest("王大明涉嫌內線交易及洗錢遭起訴，檢方具體求刑8年。");
        var indictment = Assert.Single(d.Events);
        Assert.Equal(["MARKET_ABUSE", "MONEY_LAUNDERING"], indictment.OffenceCategories);
        Assert.Equal("8年", indictment.RequestedPenalty);
        // The same term asked of each defendant.
        Assert.Equal("五年", Assert.Single(Digest("檢方起訴王大明等三人，求刑各五年。").Events).RequestedPenalty);
        Assert.Equal("6年", Assert.Single(Digest("檢方起訴王大明、李小華，求處有期徒刑各6年。").Events).RequestedPenalty);

        var final = Assert.Single(Digest("王大明詐欺案判處有期徒刑3年，緩刑5年，全案定讞。").Events, e => e.Type == NewsEventType.Conviction);
        Assert.True(final.Final);
        Assert.Equal("有期徒刑3年，緩刑5年", final.Penalty);
        Assert.False(Assert.Single(Digest("王大明判處有期徒刑3年，可上訴。").Events, e => e.Type == NewsEventType.Conviction).Final);
        Assert.False(Assert.Single(Digest("王大明案尚未定讞。").Events).Final);
        Assert.Equal("有期徒刑8年", Assert.Single(Digest("檢方求處有期徒刑10年，法院判處王大明有期徒刑8年。").Events, e => e.Type == NewsEventType.Conviction).Penalty);
    }

    // An everyday word holding an offence word is no offence (圖利 in 企圖利用, 車手 in 自行車手); the offence itself still is.
    [Theory]
    [InlineData("王大明企圖利用媒體散布謠言，遭起訴妨害名譽。", "")]
    [InlineData("王大明酒駕撞倒自行車手，遭起訴。", "")]
    [InlineData("王大明涉嫌圖利罪遭起訴。", "CORRUPTION")]
    [InlineData("王大明擔任詐騙集團車手遭起訴。", "FRAUD")]
    public void An_everyday_word_holding_an_offence_word_gives_no_offence(string news, string categories) =>
        Assert.Equal(categories, string.Join(",", Assert.Single(Digest(news).Events).OffenceCategories));

    // 恐嚇 and 妨害自由 are offences with no risk category (no predicate offence); 恐嚇取財 and 恐嚇得利 are EXTORTION, read once.
    [Theory]
    [InlineData("王大明涉嫌恐嚇取財遭起訴。", "恐嚇取財", "EXTORTION")]
    [InlineData("王大明涉嫌恐嚇得利遭起訴。", "恐嚇得利", "EXTORTION")]
    [InlineData("王大明涉嫌恐嚇鄰居遭起訴。", "恐嚇", "")]
    [InlineData("王大明涉嫌妨害自由遭起訴。", "妨害自由", "")]
    public void Threat_and_restraint_carry_no_category_extortion_of_property_does(string news, string offences, string categories)
    {
        var e = Assert.Single(Digest(news).Events);
        Assert.Equal((offences, categories), (string.Join(",", e.Offences), string.Join(",", e.OffenceCategories)));
    }

    [Fact]
    public void A_request_says_so_in_the_summary()
    {
        var d = Digest("檢方向法院聲請羈押王大明。");
        Assert.Equal("王大明：聲請羈押（尚未裁定）[S2]。", d.Summary[^1]);
    }

}
