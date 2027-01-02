using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class EventOwnerTests
{
    [Theory]
    [InlineData("檢方起訴王大明等三人。")]
    [InlineData("法院判處王大明有期徒刑2年。")]
    [InlineData("檢方對王大明提起公訴。")]
    [InlineData("法院駁回對王大明的羈押聲請。")]
    [InlineData("法院裁定王大明當庭以十萬元交保。")]
    [InlineData("王大明涉嫌詐欺遭起訴。")]
    [InlineData("王大明的律師稱王大明遭起訴。")]
    [InlineData("王大明（男，45歲）涉嫌詐欺，去年3月遭臺北地檢署起訴。")]
    [InlineData("起訴李小文及王大明。")]
    [InlineData("檢方依詐欺罪嫌將王大明移送法辦。")]
    [InlineData("法官認定王大明無羈押必要。")]
    [InlineData("王大明接受調查站約談。")]
    [InlineData("王大明犯下強盜案，一審遭判處五年徒刑。")]
    [InlineData("王大明任職期間收賄，經檢方起訴。")]
    [InlineData("王大明犯詐欺罪，併科罰金五萬元。")]
    [InlineData("Ａ１，王大明遭检方起诉。")]
    public void A_closed_form_shows_the_person_a_procedure_is_about(string news) =>
        Assert.Equal("王大明", Assert.Single(Digest(news).Events).Actor);

    [Theory]
    [InlineData("一審遭判處五年徒刑。")]
    [InlineData("市長王大明表示，一審遭判處五年徒刑。")]
    [InlineData("市長王大明宣布檢方起訴三人。")]
    [InlineData("王大明控告公司，負責人遭起訴。")]
    [InlineData("王大明與被告李小華合夥，一審遭判處五年徒刑。")]
    [InlineData("檢察官王大明到庭，隨後遭起訴。")]
    [InlineData("分局長王大明逮捕三人。")]
    [InlineData("王大明任職公司遭搜索。")]
    [InlineData("警方搜索王大明公司。")]
    [InlineData("檢方起訴詐騙王大明的集團成員。")]
    [InlineData("詐騙王大明五百萬元遭判刑三年。")]
    [InlineData("因恐嚇王大明、李小華被判刑三年。")]
    [InlineData("毆打王大明被判處有期徒刑三年。")]
    [InlineData("詐騙王大明跟李小華被判刑三年。")]
    [InlineData("詐騙王大明（化名）、李小華遭判刑三年。")]
    [InlineData("王大明之妻遭起訴。")]
    [InlineData("王大明友人遭起訴。")]
    [InlineData("王大明到庭後他遭起訴。")]
    [InlineData("王大明指某男子遭起訴。")]
    [InlineData("裁定羈押李小文有王大明在場。")]
    public void What_no_form_shows_has_no_person(string news) =>
        Assert.Null(Digest(news).Events[0].Actor);

    [Theory]
    [InlineData("檢方起訴王大明友人李小文。")]
    [InlineData("王大明遭詐騙後報警，嫌犯被捕後，法院裁定羈押。")]
    [InlineData("王大明報案後，友人到案，隨後遭羈押。")]
    [InlineData("王大明報案後，警方帶回嫌犯，隨後遭羈押。")]
    [InlineData("王大明報案後，3人到案，隨後遭羈押。")]
    [InlineData("王大明目睹乘客遭逮捕。")]
    [InlineData("王大明陪同儿子到案后遭羁押。")]
    [InlineData("王大明替女兒以十萬元交保。")]
    [InlineData("嫌犯遭逮捕，隨後遭羈押。")]
    public void Somebody_without_a_name_is_somebody_else(string news) =>
        Assert.All(NewsDigests.ReadDigest(new(news), ["王大明"]).Events, e => Assert.Null(e.Actor));

    [Theory]
    [InlineData("王大明公司被判罰金一萬元。", "")]
    [InlineData("王大明有限公司被判罰金一萬元。", "")]
    [InlineData("王大明股份有限公司遭起訴。", "")]
    [InlineData("王大明有限责任公司遭起诉。", "")]
    [InlineData("王大明 公司被判罰金一萬元。", "")]
    [InlineData("王大明　有限公司被判罚金一万元。", "")]
    [InlineData("王大明公司負責人王大明被判罰金一萬元。", "王大明")]
    [InlineData("王大明律師事務所遭起訴。", "")]
    [InlineData("王大明公司涉嫌逃稅，一審遭判處罰金一萬元。", "|")]
    [InlineData("檢方起訴王大明公司。", "")]
    [InlineData("法院判處王大明公司罰金一萬元。", "|")]
    [InlineData("王大明公司負責人被判處有期徒刑三年。", "")]
    [InlineData("王大明公司負責人李小文被判罰金一萬元。", "李小文")]
    [InlineData("王大明公司負責人王大明遭起訴。", "王大明")]
    [InlineData("王大明公司遭搜索，王大明遭起訴。", "|王大明")]
    [InlineData("王大明被判罰金一萬元。", "王大明")]
    [InlineData("王大明、李小文被判罰金一萬元。", "王大明|李小文")]
    public void A_firm_named_after_a_person_is_not_the_person(string news, string actors) =>
        Assert.Equal(actors, string.Join("|", NewsDigests.ReadDigest(new(news), ["王大明"]).Events.Select(e => e.Actor ?? "")));

    [Theory]
    [InlineData("王大明昨到法院替兒子繳納十萬元交保金。")]
    [InlineData("王大明昨到法院替儿子缴纳十万元交保金。")]
    [InlineData("王大明幫朋友繳納五萬元保釋金。")]
    public void Money_paid_for_bail_is_no_bail(string news) => Assert.Empty(NewsDigests.ReadDigest(new(news), ["王大明"]).Events);

    [Theory]
    [InlineData("警方循線逮捕王大明。", "Arrest Stated ")]
    [InlineData("王大明被裁定以十萬元交保。", "Bail Stated 十萬元")]
    [InlineData("法院裁定王大明交保金額十萬元。", "Bail Stated 十萬元")]
    [InlineData("檢方起訴冒用他人身分的王大明。", "Indictment Stated ")]
    [InlineData("檢方起訴建商王大明等3人，法院裁定羈押。", "Detention Stated ")]
    [InlineData("王大明詐騙20人得手，一審遭判處五年徒刑。", "Conviction Stated ")]
    [InlineData("法院认定王大明不具备羁押必要。", "Detention Negated ")]
    [InlineData("法院認定王大明不具羈押之必要。", "Detention Negated ")]
    [InlineData("法院認為王大明欠缺羈押必要。", "Detention Negated ")]
    [InlineData("法院認為王大明已無繼續羈押必要。", "Detention Negated ")]
    [InlineData("法院認為王大明仍有繼續羈押必要。", "Detention Stated ")]
    [InlineData("法院认为王大明已无继续羁押必要，裁定交保。", "Bail Stated ")]
    public void His_own_step_stays_his(string news, string told) => Assert.Equal("王大明 " + told, Ruled(news, "王大明").Last());

    [Theory]
    [InlineData("檢方起訴被告A及被告B。", "A Indictment Stated |B Indictment Stated ")]
    [InlineData("被告A、被告B以十萬元交保。", "A Bail Stated |B Bail Stated ")]
    [InlineData("法院裁定羈押被告A及被害人B。", "A Detention Stated ")]
    [InlineData("被告A、被告B及王大同等3人均已交保。", "A Bail Stated |B Bail Stated ")]
    [InlineData("被告A、被告B遭羈押禁見及起訴。", "A Detention Stated |B Detention Stated |A Indictment Stated |B Indictment Stated ")]
    public void A_joint_list_gives_each_of_its_people_the_procedure_and_nobody_the_sum(string news, string expected) => AssertForBoth(news, expected);

    [Theory]
    [InlineData("法院裁定被告A以五萬元交保、被告B以十萬元交保。", "A Bail Stated 五萬元|B Bail Stated 十萬元")]
    [InlineData("法院裁定被告A以五万元交保、被告B以十万元交保。", "A Bail Stated 五万元|B Bail Stated 十万元")]
    [InlineData("法院裁定羈押被告A、被告B改以十萬元交保。", "A Detention Stated |B Bail Stated 十萬元")]
    [InlineData("法院裁定羈押被告A、被告B不予羈押。", "A Detention Stated |B Detention Negated ")]
    [InlineData("檢方聲請羈押被告A獲准、被告B則遭駁回。", "A Detention Stated ")]
    [InlineData("檢方聲請羈押被告A獲准、被告B的羈押聲請遭駁回。", "A Detention Stated |B Detention Negated ")]
    [InlineData("检方声请羁押被告A遭驳回、被告B的羁押声请获准。", "A Detention Negated |B Detention Stated ")]
    [InlineData("被告A遭起訴、B遭通緝。", "A Indictment Stated |B WantedNotice Stated ")]
    [InlineData("被告A遭逮捕、羈押。", "A Arrest Stated |A Detention Stated ")]
    [InlineData("被告A遭羈押、隨後以十萬元交保。", "A Detention Stated |A Bail Stated 十萬元")]
    public void A_step_of_its_own_after_a_list_mark_opens_a_clause(string news, string expected) => AssertForBoth(news, expected);

    internal static void AssertForBoth(string news, string expected)
    {
        foreach (var named in Named([("王大明", "李小華"), ("李小華", "王大明")], news, expected))
            Assert.Equal(named.Expected, string.Join("|", Ruled(named.News, named.Profile)));
    }

    [Theory]
    [InlineData("裁定A以十萬元交保", "Bail Stated 十萬元")]
    [InlineData("裁定A改以十萬元交保", "Bail Stated 十萬元")]
    [InlineData("裁定A應以十万元交保", "Bail Stated 十万元")]
    [InlineData("裁定羈押A", "Detention Stated ")]
    [InlineData("判處A有期徒刑三年", "Conviction Stated ")]
    [InlineData("法院駁回對A的羈押聲請", "Detention Negated ")]
    public void A_new_subject_the_reader_does_not_find_leaves_the_procedure_without_a_person(string decision, string told)
    {
        foreach (var subject in new[] { "陳明", "于小華", "闕小華", "某男子", "李小文、陳小文", "陳建人" })
            foreach (var profile in new[] { "", "王大明" })
                Assert.Equal(["王大明 Detention Stated ", " " + told], Ruled($"法院裁定羈押被告王大明，{decision.Replace("A", subject)}。", profile));
    }

    [Theory]
    [InlineData("並以十萬元交保", "王大明 Bail Stated 十萬元")]
    [InlineData("法院裁定以十萬元交保", "王大明 Bail Stated 十萬元")]
    [InlineData("裁定准予以十萬元交保", "王大明 Bail Stated 十萬元")]
    [InlineData("裁定許可羈押", "王大明 Detention Stated ")]
    [InlineData("判處有期徒刑三年", "王大明 Conviction Stated ")]
    [InlineData("涉款300萬元，遭羈押", "王大明 Detention Stated ")]
    [InlineData("裁定被告以十萬元交保", " Bail Stated 十萬元")]
    [InlineData("馬上以十萬元交保", " Bail Stated 十萬元")]
    [InlineData("對其羈押", " Detention Stated ")]
    [InlineData("另案遭羈押", " Detention Stated ")]
    [InlineData("案件送審，遭羈押", "王大明 Detention Stated ")]
    [InlineData("警方逮捕李小文，隨後遭羈押", " Detention Stated ")]
    [InlineData("法官認為無逃亡之虞，決定不羈押", " Detention Negated ")]
    public void A_clause_without_a_subject_goes_on_only_where_nothing_unread_stands_in_it(string decision, string told) =>
        Assert.Equal(told, Ruled($"檢方起訴被告王大明，{decision}。", "王大明").Last());

    [Theory]
    [InlineData("被告陳明改以十萬元交保。")]
    [InlineData("被告陳明隨後遭羈押。")]
    [InlineData("被告陳明竟遭起訴。")]
    public void A_name_and_a_verb_never_make_a_person(string news) =>
        Assert.Equal("陳明", Assert.Single(Digest(news).People).Name);

    [Theory]
    [InlineData("陳明須遭羈押。")]
    [InlineData("陳明終獲釋。")]
    public void A_name_and_a_verb_never_own_an_event(string news) => Assert.All(Digest(news).Events, e => Assert.Null(e.Actor));

    [Theory]
    [InlineData("被告司徒標記詐欺案，檢方起訴司徒標記等人。", null)]
    [InlineData("被告司徒標記詐欺案，檢方起訴司徒標記。", "司徒標記")]
    public void A_name_that_surely_ends_nowhere_is_a_person_of_the_page_and_of_no_event(string news, string? actor)
    {
        var digest = Digest(news);
        Assert.Equal(("司徒標記", actor), (Assert.Single(digest.People).Name, Assert.Single(digest.Events).Actor));
    }

    [Theory]
    [InlineData("王大明與被告李小文聲請交保，法院准予王大明交保，駁回李小文交保之聲請。", "王大明 Bail Requested |李小文 Bail Requested |王大明 Bail Stated |李小文 Bail Negated ")]
    [InlineData("被告李小文，為王大明之妻，替王大明以十萬元交保。", "王大明 Bail Stated 十萬元")]
    [InlineData("王大明113年3月5日因詐欺案遭檢方起訴。另案王大明108年5月6日因洗錢案遭法院通緝。", "王大明 Indictment Stated |王大明 WantedNotice Stated ")]
    [InlineData("王大明表示，李小文遭檢方起訴。", "李小文 Indictment Stated ")]
    [InlineData("王大明遭檢方起訴，王大明遭檢方起訴。王大明遭檢方起訴。", "王大明 Indictment Stated |王大明 Indictment Stated ")]
    public void Each_step_told_is_one_event_of_the_person_beside_it_and_a_repetition_in_the_sentence_none(string news, string expected) =>
        Assert.Equal(expected.Split('|'), Digest(news).Events.Select(Row));

    [Theory]
    [InlineData(98, "王大明 Bail Requested |李小文 Bail Requested ")]
    [InlineData(99, "王大明 Indictment Stated |王大明 Bail Requested ")]
    [InlineData(100, "王大明 Indictment Stated |王大明 Indictment Stated ")]
    public void A_digest_ends_at_its_hundredth_event_even_between_two_people_of_one_step(int before, string last)
    {
        var events = Digest(string.Concat(Enumerable.Repeat("被告王大明遭檢方起訴。", before)) + "王大明與被告李小文聲請交保。").Events;

        Assert.Equal((100, last), (events.Count, string.Join('|', events.TakeLast(2).Select(Row))));
    }

    internal static IEnumerable<string> Ruled(string news, string profile) =>
        NewsDigests.ReadDigest(new(news), [profile]).Events.Where(e => e.Certainty != NewsCertainty.Requested).Select(Row);
}
