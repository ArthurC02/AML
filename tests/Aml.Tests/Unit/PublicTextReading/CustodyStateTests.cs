using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigests), typeof(SaidStep), Rule = "case-and-explanation.md#the-news-digest")]
public sealed class CustodyStateTests
{
    [Theory]
    [InlineData("檢方聲請羈押王大明。", "Detention Requested 王大明")]
    [InlineData("法院裁定羈押王大明。", "Detention Granted 王大明")]
    [InlineData("王大明遭檢方聲請羈押禁見獲准。", "Detention Granted 王大明")]
    [InlineData("檢方對王大明聲請羈押禁見獲准。", "Detention Granted 王大明")]
    [InlineData("王大明遭檢方聲請羈押獲准。", "Detention Granted 王大明")]
    [InlineData("檢方對王大明聲請羈押獲准。", "Detention Granted 王大明")]
    [InlineData("檢方聲請羈押王大明並禁止接見獲准。", "Detention Granted 王大明")]
    [InlineData("法院裁准羈押王大明並禁見之聲請。", "Detention Granted 王大明")]
    [InlineData("檢方對王大明聲請羈押禁見。", "Detention Requested 王大明")]
    [InlineData("王大明遭檢方聲請羈押禁見未獲准。", "Detention Refused 王大明")]
    [InlineData("王大明遭檢方聲請羈押禁見是否獲准仍待法院裁定。", "Detention Uncertain 王大明")]
    [InlineData("法院駁回羈押王大明之聲請，諭令王大明以十萬元交保。", "Detention Refused 王大明", "Bail  王大明")]
    [InlineData("王大明遭裁定羈押，當晚送押。", "Detention Granted,Executed 王大明")]
    [InlineData("王大明遭裁定羈押，隨即解送臺北看守所。", "Detention Granted,Executed 王大明")]
    [InlineData("法院裁定羈押王大明，當晚送看守所羈押。", "Detention Granted,Executed 王大明")]
    [InlineData("法院裁定羈押王大明，隨即送看守所羈押。", "Detention Granted,Executed 王大明")]
    [InlineData("法院裁定羈押王大明。王大明已送往看守所執行羈押。", "Detention Granted 王大明", "Detention Executed 王大明")]
    [InlineData("王大明送交文件至看守所。")]
    [InlineData("王大明昨日送看守所羈押。", "Detention Executed 王大明")]
    [InlineData("王大明遭解送臺北看守所羈押。", "Detention Executed 王大明")]
    [InlineData("法院裁准羈押，警方將王大明送看守所。", "Detention Granted ?", "Detention Executed 王大明")]
    [InlineData("检察院对王大明批准逮捕。", "Arrest Granted 王大明")]
    [InlineData("检察院对王大明不批准逮捕。", "Arrest Refused 王大明")]
    [InlineData("公安机关对王大明提请批准逮捕。", "Arrest Requested 王大明")]
    [InlineData("王大明已被执行逮捕。", "Arrest Executed 王大明")]
    [InlineData("公安机关依法对王大明执行逮捕。", "Arrest Executed 王大明")]
    [InlineData("王大明因涉嫌诈骗被公安机关执行逮捕。", "Arrest Executed 王大明")]
    [InlineData("警方逮捕王大明。", "Arrest Unstated 王大明")]
    [InlineData("王大明遭羈押。", "Detention Unstated 王大明")]
    [InlineData("王大明尚未送押。")]
    [InlineData("警方將於明日將王大明送看守所。")]
    [InlineData("王大明待送看守所。")]
    [InlineData("法院將王大明送看守所羈押的可能性高。", "Detention Unstated 王大明")]
    public void Each_step_of_custody_tells_what_its_own_sentence_says_of_the_person(string news, params string[] expected) =>
        Assert.Equal(expected, Told(news));

    [Theory]
    [InlineData("法院裁定羈押王大明，並執行羈押被告李小文。", "Detention Granted 王大明", "Detention Executed 李小文")]
    [InlineData("法院裁定羈押王大明，被告李小文當晚送押。", "Detention Granted 王大明", "Detention Executed 李小文")]
    [InlineData("法院裁定羈押王大明，另案被告當晚送押。", "Detention Granted 王大明")]
    [InlineData("法院裁定羈押王大明，另案男子已執行羈押。", "Detention Granted 王大明", "Detention Unstated ?")]
    [InlineData("检方批准逮捕王大明，警方已执行逮捕。", "Arrest Granted 王大明", "Arrest Executed ?")]
    [InlineData("警方當晚送押。")]
    [InlineData("檢方聲請羈押王大明，隨即裁押。", "Detention Requested 王大明")]
    [InlineData("王大明已執行羈押，但警方否認。", "Detention Uncertain 王大明")]
    [InlineData("王大明已執行羈押，仍否認犯行。", "Detention Executed 王大明")]
    [InlineData("王大明已執行羈押，但家屬否認。", "Detention Uncertain 王大明")]
    [InlineData("法院裁定羈押王大明，檢方否認有濫權。", "Detention Granted 王大明")]
    public void No_step_is_carried_out_for_a_person_the_sentence_does_not_say_it_of(string news, params string[] expected) =>
        Assert.Equal(expected, Told(news));

    [Theory]
    [InlineData("法院駁回羈押王大明之聲請，當晚送押。")]
    [InlineData("法院不准羈押王大明，當晚送看守所。")]
    [InlineData("檢方聲請羈押王大明，當晚送押。")]
    [InlineData("檢方聲請羈押王大明，當晚送看守所羈押。")]
    [InlineData("檢方聲請羈押王大明，隨即執行羈押。")]
    [InlineData("法院諭知王大明交保，當晚送看守所。")]
    [InlineData("警方並未逮捕王大明，隨即送看守所。")]
    [InlineData("警方預計逮捕王大明，並送看守所。")]
    [InlineData("法院未裁定羈押王大明，當晚送押。")]
    [InlineData("李小文遭裁定羈押，王大明遭聲請羈押，當晚送押。")]
    [InlineData("法院擬裁定羈押王大明，當晚送押。")]
    [InlineData("法院可能裁定羈押王大明，隨後送押。")]
    [InlineData("法院若裁定羈押王大明，當晚送押。")]
    [InlineData("如法院裁定羈押王大明，王大明當晚送押。")]
    [InlineData("法院是否裁定羈押王大明，王大明當晚送押。")]
    public void A_step_that_names_nobody_is_carried_out_only_after_a_grant_or_an_execution_of_the_same_person(string news) =>
        Assert.DoesNotContain(Read(news).Events, e => e.Actor is not null && e.ProcedureStates?.Contains(ProcedureState.Executed) == true);

    [Theory]
    [InlineData("檢方聲請羈押王大明，法院裁定羈押，當晚送押。", "Detention Requested 王大明", "Detention Granted,Executed 王大明")]
    [InlineData("警方逮捕王大明，警方將王大明送看守所。", "Arrest Unstated 王大明", "Detention Executed 王大明")]
    public void A_later_step_follows_the_nearest_one_of_the_person_or_names_him_itself(string news, params string[] expected) =>
        Assert.Equal(expected, Told(news));

    [Theory]
    [InlineData("王大明羈押期間聲請交保，法院駁回交保聲請，目前仍在押。", ProcedureState.Unstated)]
    [InlineData("王大明羈押禁見獲准交保。", ProcedureState.Unstated)]
    [InlineData("王大明羈押獲准交保。", ProcedureState.Unstated)]
    [InlineData("王大明羈押禁見獲准停止羈押。", ProcedureState.Unstated)]
    [InlineData("王大明遭羈押禁見經法院裁准交保。", ProcedureState.Unstated)]
    [InlineData("法官裁定王大明羈押，其後王大明聲請交保。", ProcedureState.Granted)]
    [InlineData("王大明羈押期間聲請交保遭法院駁回。", ProcedureState.Unstated)]
    [InlineData("王大明羈押期間聲請交保不獲准。", ProcedureState.Unstated)]
    [InlineData("王大明羈押期間多次向法院聲請停止羈押。", ProcedureState.Unstated)]
    [InlineData("法院駁回羈押中王大明交保之聲請。", ProcedureState.Unstated)]
    [InlineData("王大明聲請交保遭駁回仍遭羈押。", ProcedureState.Unstated)]
    [InlineData("王大明羈押期間檢方聲請簡易判決處刑。", ProcedureState.Unstated)]
    [InlineData("王大明遭羈押聲請法院交保。", ProcedureState.Unstated)]
    [InlineData("律師為王大明聲請解除羈押。", ProcedureState.Unstated)]
    [InlineData("律師為王大明聲請撤銷原羈押裁定。", ProcedureState.Unstated)]
    [InlineData("律師為王大明聲請審查羈押必要性。", ProcedureState.Unstated)]
    [InlineData("律師為王大明聲請羈押審查遭駁回。", ProcedureState.Unstated)]
    [InlineData("律師為王大明聲請變更羈押處所。", ProcedureState.Unstated)]
    [InlineData("檢方聲請撤銷交保改羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方聲請撤銷緩刑並羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方聲請變更為羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方聲請將王大明限制住居變更為羈押。", ProcedureState.Requested)]
    [InlineData("警方報請檢察官審查聲請羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方聲請逮捕王大明改以羈押。", ProcedureState.Requested)]
    [InlineData("法院駁回檢方聲請撤銷緩刑並羈押王大明。", ProcedureState.Refused)]
    [InlineData("法院羈押審查庭駁回檢方聲請羈押王大明。", ProcedureState.Refused)]
    [InlineData("檢方聲請羈押王大明遭駁回。", ProcedureState.Refused)]
    [InlineData("檢方聲請羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方聲請拘提並羈押王大明。", ProcedureState.Requested)]
    [InlineData("檢方偵辦後向法院聲請裁定羈押王大明。", ProcedureState.Requested)]
    [InlineData("法院駁回羈押王大明之聲請並諭令交保。", ProcedureState.Refused)]
    [InlineData("法院駁回羈押王大明的聲請改以十萬元交保。", ProcedureState.Refused)]
    public void A_request_is_told_of_the_procedure_it_asks_for_alone(string news, ProcedureState expected)
    {
        var read = Read(news);
        Assert.Equal([expected], read.Events.Where(e => e.Type == NewsEventType.Detention).SelectMany(e => e.ProcedureStates ?? []));
        var summary = string.Join('\n', read.Cite(new("N1", "標題", "某報", null, news), "S1").Summary);
        Assert.Equal(expected == ProcedureState.Requested, summary.Contains("聲請羈押", StringComparison.Ordinal));
        Assert.Equal(expected == ProcedureState.Refused, summary.Contains("未羈押", StringComparison.Ordinal));
    }

    [Fact]
    public void Kinds_of_events_past_the_eighth_are_cut_and_no_state_of_custody_takes_the_place_of_one()
    {
        const string kinds = "王大明遭約談。王大明遭起訴。王大明遭通緝。王大明遭逮捕。王大明遭移送。王大明遭交保。王大明遭法院裁定羈押。王大明隨後送押。王大明遭羈押。王大明遭引渡。王大明遭搜索。";
        var line = Read(kinds).Cite(new("N1", "標題", "某報", null, kinds), "S1").Summary[^1];
        Assert.Contains("羈押（報導載明准許，非執行）；羈押（報導載明已執行）；", line, StringComparison.Ordinal);
        Assert.DoesNotContain("；羈押（是否已執行", line, StringComparison.Ordinal);
        Assert.EndsWith("；遣返或引渡[S1]。", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("王大明遭裁定羈押，當晚送押。", "王大明：羈押（報導載明准許，非執行）、羈押（報導載明已執行）[S1]。")]
    [InlineData("法院裁定羈押王大明。王大明隨後送押。", "王大明：羈押（報導載明准許，非執行）；羈押（報導載明已執行）[S1]。")]
    [InlineData("检察院对王大明不批准逮捕。", "王大明：未逮捕或拘提（報導載明駁回或不准）[S1]。")]
    [InlineData("公安机关对王大明提请批准逮捕。", "王大明：聲請逮捕或拘提（僅聲請，非裁定）[S1]。")]
    [InlineData("法院裁准羈押王大明之聲請。", "王大明：羈押（報導載明准許，非執行）[S1]。")]
    [InlineData("王大明遭羈押。", "王大明：羈押（是否已執行，請核對原文）[S1]。")]
    public void The_summary_tells_an_earlier_step_beside_the_later_one_and_never_the_one_for_the_other(string news, string line) =>
        Assert.Contains(line, Read(news).Cite(new("N1", "標題", "某報", null, news), "S1").Summary);

    private static IEnumerable<string> Told(string news) =>
        Read(news).Events.Select(e => $"{e.Type} {string.Join(',', e.ProcedureStates ?? [])} {e.Actor ?? "?"}");

    private static NewsDigestReading Read(string news) => NewsDigests.ReadDigest(new(news), ["王大明"]);
}
