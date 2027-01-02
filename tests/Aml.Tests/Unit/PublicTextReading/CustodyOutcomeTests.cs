using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EventOwners))]
public class CustodyOutcomeTests
{
    private static List<NewsEvent> Read(string news) => [.. NewsDigests.ReadDigest(new(news), ["王大明"]).Events];

    private static string Told(string news) => string.Join("|", Read(news).Select(e => $"{e.Actor ?? "?"} {e.Type} {string.Join(',', e.ProcedureStates ?? [])}".TrimEnd()));

    [Theory]
    [InlineData("檢方聲請羈押王大明，法院裁准。", "王大明 Detention Granted")]
    [InlineData("檢方聲請羈押王大明，法院開庭後，裁准。", "王大明 Detention Granted")]
    [InlineData("檢方聲請羈押王大明，獲准。", "王大明 Detention Granted")]
    [InlineData("檢方聲請羈押王大明，經法院裁准。", "王大明 Detention Granted")]
    [InlineData("王大明涉嫌洗錢，檢方訊後聲請羈押。", "王大明 Detention Requested")]
    [InlineData("检察机关依法以涉嫌受贿罪对犯罪嫌疑人王大明作出逮捕决定。", "王大明 Arrest Granted")]
    [InlineData("檢察院依法對王大明決定逮捕。", "王大明 Arrest Granted")]
    [InlineData("檢察院依法對犯罪嫌疑人王大明批准逮捕。", "王大明 Arrest Granted")]
    [InlineData("警方決定逮捕王大明。", "王大明 Arrest Unstated")]
    [InlineData("檢察院尚未對王大明作出逮捕決定。", "王大明 Arrest Unstated")]
    [InlineData("王大明被批捕。", "王大明 Arrest Granted")]
    [InlineData("公安機關提請批捕王大明。", "王大明 Arrest Requested")]
    public void Each_step_has_its_person_and_state(string news, string expected) => Assert.Equal(expected, Told(news));

    [Theory]
    [InlineData("法院裁定李小文、王大明羈押禁見。", "王大明 Detention Granted")]
    [InlineData("法院裁定李小文及王大明2人均羈押禁見。", "王大明 Detention Granted")]
    [InlineData("法院裁定羈押李小文、王大明。", "王大明 Detention Granted")]
    [InlineData("法院裁定王大明、李小文羈押禁見，陳大華以十萬元交保。", "王大明 Detention Granted|? Bail")]
    [InlineData("檢察院依法對李小文、王大明批准逮捕。", "王大明 Arrest Granted")]
    [InlineData("檢察機關以涉嫌詐欺罪對王大明、李小文兩人批准逮捕。", "王大明 Arrest Granted")]
    [InlineData("檢察院對王大明、林明不批准逮捕。", "王大明 Arrest Refused")]
    [InlineData("檢察院對王大明、林明未批准逮捕。", "王大明 Arrest Negated")]
    [InlineData("檢察院對王大明、林明擬批准逮捕。", "王大明 Arrest Uncertain")]
    [InlineData("檢察院對王大明及其弟李小文批准逮捕。", "? Arrest Unstated")]
    [InlineData("法院裁定撤銷、王大明羈押。", "王大明 Detention Unstated")]
    public void One_ruling_holds_for_every_person_it_lists(string news, string expected) => Assert.Equal(expected, Told(news));

    [Theory]
    [InlineData("法院裁定王姓主嫌及李女兩人均羈押禁見。", "王姓主嫌", "Detention Granted")]
    [InlineData("法院裁定王姓主嫌及李女兩人均羈押禁見。", "李女", "Detention Granted")]
    [InlineData("法院裁定王姓職員及李姓經理羈押禁見，張姓助理交保。", "王姓職員", "Detention Granted")]
    [InlineData("法院裁定王姓職員及李姓經理羈押禁見，張姓助理交保。", "李姓經理", "Detention Granted")]
    [InlineData("法院裁定王姓職員及李姓經理羈押禁見，張姓助理交保。", "張姓助理", "Bail ")]
    [InlineData("法院裁定王大明、李小文、林姓主嫌2人均羈押禁見。", "王大明", "")]
    [InlineData("法院裁定王大明、李小文及張姓兩人均羈押。", "王大明", "")]
    [InlineData("法院裁定王大明妻子及李姓友人羈押。", "王大明", "")]
    [InlineData("法院判決王大明妻子及李姓友人有期徒刑三年。", "王大明", "")]
    [InlineData("檢察院對同姓友人、王大明批准逮捕。", "王大明", "")]
    [InlineData("檢察院對王姓職員、李姓經理不批准逮捕。", "王姓職員", "Arrest Refused")]
    [InlineData("檢察院對王姓職員、李姓經理暫緩批准逮捕。", "王姓職員", "Arrest Unstated")]
    [InlineData("法院裁定王大明及李姓經理之妻羈押。", "李姓經理", "")]
    [InlineData("王姓主嫌及李女有滅證之虞，法院因此裁定羈押禁見。", "李女", "")]
    public void A_list_has_the_same_people_whichever_of_them_is_the_profile(string news, string profile, string expected) =>
        Assert.Equal(expected, string.Join("|", NewsDigests.ReadDigest(new(news), [profile]).Events.Where(e => e.Actor == profile).Select(e => $"{e.Type} {string.Join(',', e.ProcedureStates ?? [])}")));

    [Theory]
    [InlineData("警方否認王大明已獲釋。", NewsSource.Media)]
    [InlineData("警方發言人否認王大明已獲釋。", NewsSource.Media)]
    [InlineData("法院裁定王大明羈押。高院否認原裁定撤銷。", NewsSource.Media)]
    [InlineData("王大明否認遭羈押。", NewsSource.Defence)]
    [InlineData("王大明在法院否認遭羈押。", NewsSource.Defence)]
    [InlineData("檢方指王大明否認遭羈押。", NewsSource.Defence)]
    [InlineData("王大明步出法院否認遭羈押。", NewsSource.Defence)]
    [InlineData("王大明今天現身地檢署否認遭羈押。", NewsSource.Defence)]
    [InlineData("臺北地檢署否認王大明已獲釋。", NewsSource.Media)]
    public void What_an_authority_denies_is_not_told_as_the_defence(string news, NewsSource source) => Assert.Equal(source, Read(news)[^1].Source);

    [Theory]
    [InlineData("法院裁定王大明羈押，檢方抗告後，高院撤銷原裁定發回更裁。", true)]
    [InlineData("法院裁定王大明羈押，辯護人聲請撤銷原裁定遭駁回。", false)]
    [InlineData("法院裁定王大明羈押，高院駁回抗告。", false)]
    [InlineData("法院裁定王大明羈押，李小華部分高院撤銷原裁定。", false)]
    [InlineData("桃園地院裁定王大明以五十萬元交保，檢方認為有串證之虞，提起抗告，高院認為理由未備，撤銷原裁定，發回更裁。", true)]
    [InlineData("法院裁定王大明羈押。高院撤銷原裁定，發回地院更裁。", true)]
    [InlineData("法院裁定王大明羈押。王大明提起抗告，高院拒絕撤銷原裁定。", false)]
    [InlineData("法院裁定王大明羈押。檢方另就李小文提起抗告，高院撤銷原裁定。", false)]
    [InlineData("法院裁定王大明羈押，李小文以十萬元交保。檢方抗告後，高院撤銷原裁定，發回更裁。", false)]
    [InlineData("法院裁定王大明羈押，王大明提起抗告，盼高院撤銷原裁定。", false)]
    [InlineData("法院裁定王大明羈押。另案高院撤銷原裁定，發回更裁。", false)]
    [InlineData("法院裁定王大明羈押。被告李小文抗告後，高院撤銷原裁定。", false)]
    [InlineData("法院裁定王大明與李小文均羈押禁見，高院將原裁定全部撤銷，發回地院更裁。", true)]
    [InlineData("法院裁定王大明羈押。高院廢棄原裁定，發回更為裁定。", true)]
    [InlineData("法院裁定羈押王大明，高等法院認抗告有理由，原裁定撤銷，發回地方法院。", true)]
    [InlineData("法院裁定王大明羈押，高院撤銷羈押裁定。", true)]
    [InlineData("法院裁定王大明、李小文羈押。高院撤銷原裁定關於李小文部分。", false)]
    [InlineData("法院裁定王大明羈押，高院駁回撤銷原裁定之聲請。", false)]
    [InlineData("法院裁定王大明羈押，高院維持原裁定。", false)]
    [InlineData("法院裁定王大明羈押。王大明抗告，高院認原裁定無撤銷事由，駁回抗告。", false)]
    public void A_ruling_set_aside_later_is_told_beside_it(string news, bool setAside)
    {
        var digest = NewsDigests.ReadDigest(new(news), ["王大明"]);

        Assert.Equal(setAside, digest.Events.WithVacated(digest.People)[0].Vacated);
    }

    [Theory]
    [InlineData("警方否認王大明已獲釋。", NewsCertainty.Hedged)]
    [InlineData("王大明否認遭羈押。", NewsCertainty.Hedged)]
    [InlineData("王大明獲釋的傳聞不實。", NewsCertainty.Hedged)]
    [InlineData("法院將於下週釋放王大明。", NewsCertainty.Hedged)]
    [InlineData("王大明否認洗錢遭羈押。", NewsCertainty.Stated)]
    [InlineData("王大明否認犯行已遭起訴。", NewsCertainty.Stated)]
    [InlineData("王大明否認犯行後已遭羈押。", NewsCertainty.Stated)]
    [InlineData("檢方澄清已起訴王大明。", NewsCertainty.Stated)]
    [InlineData("警方將在逃通緝犯王大明逮捕到案。", NewsCertainty.Stated)]
    [InlineData("警方將王大明釋放。", NewsCertainty.Stated)]
    [InlineData("公安機關當日釋放王大明。", NewsCertainty.Stated)]
    public void A_step_denied_rumoured_or_still_to_come_is_not_told_as_done(string news, NewsCertainty certainty) => Assert.Equal(certainty, Read(news)[0].Certainty);

    [Fact]
    public void A_ruling_is_not_told_of_the_court_that_sets_it_aside()
    {
        Assert.Null(Read("法院裁定王大明羈押，高院撤銷羈押裁定。")[0].Agency);
        Assert.Equal("高院", Read("高院開庭後，裁定王大明羈押。")[0].Agency);
    }

    [Theory]
    [InlineData("法院裁定王明羈押。", true)]
    [InlineData("檢察院對王明作出批准逮捕決定。", true)]
    [InlineData("公安機關對王明執行逮捕。", true)]
    [InlineData("法院諭令王明交保。", true)]
    [InlineData("檢察機關依法對犯罪嫌疑人王明作出逮捕決定。", true)]
    [InlineData("被告王明通過世後，法院裁定沒收。", false)]
    [InlineData("被告王明先後遭起訴。", false)]
    [InlineData("被告王明三年前遭起訴。", false)]
    [InlineData("法院裁定王明華羈押。", false)]
    [InlineData("公安機關對王明執依法逮捕。", false)]
    public void A_name_of_two_characters_ends_before_the_words_of_a_step(string news, bool named) =>
        Assert.Equal(named, NewsDigests.ReadDigest(new(news), ["王明"]).People.Any(p => p.Name == "王明"));

    [Theory]
    [InlineData("法院裁定王大明限制出境。", "交保或釋放（報導用語：限制出境）")]
    [InlineData("法院裁定王大明停止羁押。", "交保或釋放（報導用語：停止羈押）")]
    [InlineData("王大明獲假釋。", "交保或釋放（報導用語：假釋）")]
    [InlineData("法院裁定王大明以十萬元交保。", "交保或釋放（十萬元）")]
    [InlineData("法院裁定王大明交保，李小文限制出境。", "交保或釋放")]
    [InlineData("法院裁定王大明限制出境，李小文限制住居。", "交保或釋放")]
    public void A_release_is_told_in_the_report_s_word_where_it_has_only_one(string news, string phrase) => Assert.Equal(phrase, Read(news)[0].Phrase());

    [Fact]
    public void A_quote_cut_short_gives_no_word_for_a_release() =>
        Assert.All(Read($"法院裁定李小文限制出境，{string.Concat(Enumerable.Repeat("全案另有其他共犯在逃，", 20))}法院裁定王大明以十萬元交保。"), e => Assert.DoesNotContain("報導用語", e.Phrase(), StringComparison.Ordinal));

    [Fact]
    public void A_bail_and_a_later_ban_on_leaving_are_both_told() =>
        Assert.Contains("王大明：交保或釋放（十萬元）；交保或釋放（報導用語：限制出境）", string.Concat(NewsDigestInputs.Digest("法院裁定王大明以十萬元交保。法院裁定王大明限制出境。").Summary), StringComparison.Ordinal);
}
