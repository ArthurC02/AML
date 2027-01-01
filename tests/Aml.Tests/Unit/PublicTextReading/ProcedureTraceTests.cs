using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ProcedureTrace), typeof(SaidState))]
public sealed class ProcedureTraceTests
{
    private const string Two = "檢方聲押王大明、陳小華，法院裁押王大明，陳小華交保。";
    private const string Group = "陳大明與陳乙華到案，其中一人交保。";

    [Theory]
    [InlineData("王大明被聲請羈押。", "Detention Requested 羈押@6 [聲請] Direct Kept")]
    [InlineData("法院裁准羈押王大明。", "Detention Granted 羈押@4 [裁准] Direct Kept")]
    [InlineData("王大明經裁准羈押，當晚送押。", "Detention Granted 羈押@6 [裁准] Direct Kept", "Detention Executed 送押@11 [送押] Direct Kept")]
    [InlineData("法院駁回羈押王大明之聲請。", "Detention Refused 羈押@4 [駁回,聲請] Direct Kept")]
    [InlineData("王大明遭裁定羈押，抗告駁回。", "Detention Granted 羈押@6 [裁定] Direct Kept", "Appeal Refused 抗告@9 [駁回] Unresolved Kept")]
    [InlineData("检方批准逮捕王大明，警方已执行逮捕。", "Arrest Granted 逮捕@4 [批准] Direct Kept", "Arrest Executed 逮捕@15 [执行] Unresolved Kept")]
    [InlineData("檢方聲請羈押王大明獲准。", "Detention Granted 羈押@4 [聲請,獲准] Direct Kept")]
    [InlineData("王大明尚未送押。", "Detention Negated 送押@5 [送押] Direct WordNotRead")]
    [InlineData("王大明恐遭裁定羈押。", "Detention Uncertain 羈押@7 [] Direct Kept")]
    [InlineData("法院裁准羈押王大明之聲請。", "Detention Granted 羈押@4 [裁准,聲請] Direct Kept")]
    [InlineData("檢方依法院裁定聲請羈押王大明。", "Detention Requested 羈押@9 [聲請] Direct Kept")]
    [InlineData("執行長王大明遭聲請羈押。", "Detention Requested 羈押@9 [聲請] Direct Kept")]
    [InlineData("警方將執行逮捕王大明。", "Arrest Uncertain 逮捕@5 [] Direct Kept")]
    [InlineData("警方準備執行逮捕王大明。", "Arrest Uncertain 逮捕@6 [] Direct Kept")]
    [InlineData("警方將王大明送押。", "Detention Executed 送押@6 [送押] Direct Kept")]
    [InlineData("法院核准警方執行逮捕王大明。", "Arrest Granted 逮捕@8 [核准] Direct Kept")]
    [InlineData("法院核准警方當晚執行逮捕王大明。", "Arrest Granted 逮捕@10 [核准] Direct Kept")]
    [InlineData("法院核准警方當日執行逮捕王大明。", "Arrest Granted 逮捕@10 [核准] Direct Kept")]
    [InlineData("法院核准警方當天執行逮捕王大明。", "Arrest Granted 逮捕@10 [核准] Direct Kept")]
    [InlineData("法院核准警方明日執行逮捕王大明。", "Arrest Granted 逮捕@10 [核准] Direct Kept")]
    [InlineData("法院核准警方隨即執行逮捕王大明。", "Arrest Granted 逮捕@10 [核准] Direct Kept")]
    [InlineData("法院核准警方到場並執行逮捕王大明。", "Arrest Unstated 逮捕@11 [] Direct Kept")]
    [InlineData("法院核准警方對已到案之王大明執行逮捕。", "Arrest Unstated 逮捕@16 [] Unresolved Kept")]
    [InlineData("法院核准逮捕王大明，警方當晚已執行逮捕。", "Arrest Granted 逮捕@4 [核准] Direct Kept", "Arrest Executed 逮捕@17 [執行] Unresolved Kept")]
    [InlineData("警方獲准後執行逮捕王大明。", "Arrest Executed 逮捕@7 [執行] Direct Kept")]
    [InlineData("警方將在場的王大明送押。", "Detention Unstated 送押@9 [] Direct WordNotRead")]
    [InlineData("警方將在明日執行逮捕王大明。", "Arrest Uncertain 逮捕@8 [] Direct Kept")]
    [InlineData("王大明待審期間遭法院裁定羈押。", "Detention Granted 羈押@12 [裁定] Direct Kept")]
    [InlineData("王大明因招待不周遭裁定羈押。", "Detention Granted 羈押@11 [裁定] Direct Kept")]
    [InlineData("王大明待送押。", "Detention Uncertain 送押@4 [] Direct WordNotRead")]
    [InlineData("王姓男子遭裁定羈押。", "Detention Granted 羈押@7 [裁定] Alias Kept")]
    [InlineData("法院裁定羈押王大明、被告李小文。", "Detention Granted 羈押@4 [裁定] Group Kept")]
    public void Each_step_is_told_with_its_state_its_words_and_its_person(string news, params string[] expected)
    {
        var told = ProcedureTrace.Of(new(news), ["王大明"]);
        Assert.All(told.SelectMany(o => o.StateWords.Append(o.Trigger).Concat(o.Candidates.Select(c => c.Written))), p => Assert.Equal(news[p.Start..p.End], p.Text));
        Assert.Equal(expected, told.Select(o => $"{o.Type} {o.State} {o.Trigger.Text}@{o.Trigger.Start} [{string.Join(",", o.StateWords.Select(w => w.Text))}] {o.Path} {o.Digest}"));
    }

    [Theory]
    [InlineData(Two, "王大明", "陳小華", "Detention Requested Direct Kept: 王大明 Owner, 陳小華 NotRecognised",
        "Detention Granted Direct WordNotRead: 陳小華 NotRecognised, 王大明 Owner", "Bail Unstated Unresolved Kept: 王大明 NoFormNamesOne, 陳小華 NotRecognised")]
    [InlineData(Two, "陳小華", "王大明", "Detention Requested Direct Kept: 王大明 NotRecognised, 陳小華 Owner",
        "Detention Granted Unresolved WordNotRead: 王大明 NotRecognised, 陳小華 NoFormNamesOne", "Bail Unstated Direct Kept: 王大明 NotRecognised, 陳小華 Owner")]
    [InlineData(Group, "陳大明", "陳乙華", "Bail Unstated Unresolved Kept: 陳大明 NoFormNamesOne, 陳乙華 NotRecognised")]
    public void Every_person_of_the_sentence_is_a_candidate_with_the_reason_he_is_or_is_not_the_one(string news, string profile, string known, params string[] expected) =>
        Assert.Equal(expected, ProcedureTrace.Of(new(news), [profile], known)
            .Select(o => $"{o.Type} {o.State} {o.Path} {o.Digest}: {string.Join(", ", o.Candidates.Select(c => $"{c.Written.Text} {c.Standing}"))}"));

    [Theory]
    [InlineData("检察院依法对王大明不批准逮捕。", "逮捕 Refused [不批准]")]
    [InlineData("检察院对王大明作出不批准逮捕决定。", "逮捕 Refused [不批准]")]
    [InlineData("检察院对王大明作出不予批准逮捕的决定。", "逮捕 Refused [不予批准]")]
    [InlineData("檢察院依法對王大明不批准逮捕。", "逮捕 Refused [不批准]")]
    [InlineData("檢察院對王大明作出不批准逮捕決定。", "逮捕 Refused [不批准]")]
    [InlineData("檢察院不批准執行逮捕王大明。", "逮捕 Refused [不批准]")]
    [InlineData("检察院尚未批准逮捕王大明。", "逮捕 Negated [批准]")]
    [InlineData("公安机关对王大明提请批准逮捕。", "逮捕 Requested [提请]")]
    [InlineData("公安机关提请人民检察院批准逮捕王大明。", "逮捕 Requested [提请]")]
    [InlineData("公安机关依法对王大明刑事拘留并提请批准逮捕。检察院依法对王大明不批准逮捕。", "刑事拘留 Unstated []", "逮捕 Requested [提请]", "逮捕 Refused [不批准]")]
    [InlineData("警方逮捕王大明後聲請羈押。", "逮捕 Unstated []", "羈押 Requested [聲請]")]
    [InlineData("檢方聲請搜索及羈押王大明。", "搜索 Requested [聲請]", "羈押 Requested []")]
    [InlineData("檢察官聲請簡易判決處刑王大明。", "聲請簡易判決處刑 Unstated [聲請]")]
    [InlineData("检察院对王大明批准逮捕。", "逮捕 Granted [批准]")]
    [InlineData("法院核准後天執行逮捕王大明。", "逮捕 Granted [核准]")]
    [InlineData("法院核准後日執行逮捕王大明。", "逮捕 Granted [核准]")]
    [InlineData("法院核准後執行逮捕王大明。", "逮捕 Executed [執行]")]
    public void An_approval_word_counts_only_where_it_is_neither_denied_nor_asked_for(string news, params string[] expected) =>
        Assert.Equal(expected, ProcedureTrace.Of(new(news), ["王大明"]).Select(o => $"{o.Trigger.Text} {o.State} [{string.Join(",", o.StateWords.Select(w => w.Text))}]"));

    [Theory]
    [InlineData("法院撤銷羈押王大明之裁定。")]
    [InlineData("高院廢棄羈押王大明之裁定。")]
    [InlineData("高院撤銷交保裁定，王大明遭羈押。")]
    [InlineData("法院拒絕核准羈押王大明。")]
    [InlineData("法院拒絕裁定王大明交保。")]
    [InlineData("法院不同意裁准王大明交保。")]
    [InlineData("王大明未獲法院裁准交保。")]
    [InlineData("王大明不获准交保。")]
    [InlineData("王大明未獲裁定羈押。")]
    [InlineData("法院無法裁定羈押王大明。")]
    [InlineData("法院不應裁定羈押王大明。")]
    [InlineData("王大明疑遭裁定羈押。")]
    [InlineData("外界質疑法院裁定羈押王大明。")]
    [InlineData("網傳王大明遭裁定羈押。")]
    [InlineData("王大明否認遭裁定羈押。")]
    [InlineData("法院傾向裁准羈押王大明。")]
    [InlineData("法院應會裁定羈押王大明。")]
    [InlineData("法院裁定羈押王大明的可能性高。")]
    [InlineData("王大明不服羈押裁定提起抗告，高院駁回。")]
    [InlineData("法院明日裁定羈押王大明。")]
    [InlineData("法院裁定暫緩羈押王大明。")]
    [InlineData("外界質疑警方執行逮捕王大明。")]
    [InlineData("警方拒絕將王大明送押。")]
    [InlineData("王大明涉嫌妨礙警方執行逮捕。")]
    [InlineData("王大明因逃亡無法執行羈押。")]
    [InlineData("王大明因疫情暫緩送押。")]
    [InlineData("王大明因證據不足未裁定羈押。")]
    [InlineData("王大明因法院撤銷裁定羈押。")]
    [InlineData("王大明涉嫌妨礙法院裁定羈押。")]
    [InlineData("法院裁定前羈押王大明。")]
    [InlineData("法院裁定羈押王大明之聲請。")]
    [InlineData("法院裁定羈押王大明的決定。")]
    [InlineData("法院裁定羈押王大明（未獲准）。")]
    [InlineData("法院裁定王大明（未獲准）羈押。")]
    public void A_ruling_undone_refused_doubted_or_expected_is_never_told_as_given_or_done(string news) =>
        Assert.DoesNotContain(ProcedureTrace.Of(new(news), ["王大明"]), o => o.State is ProcedureState.Granted or ProcedureState.Executed);

    [Theory]
    [InlineData("臺北地院昨日裁定羈押王大明。")]
    [InlineData("臺灣臺北地方法院當庭諭令王大明以十萬元交保。")]
    [InlineData("王大明涉嫌詐欺，遭法院裁定羈押禁見。")]
    [InlineData("王大明昨日經法官裁定羈押2個月。")]
    [InlineData("王大明羈押獲法院裁准。")]
    [InlineData("法院昨晚裁定羈押王大明（45歲）。")]
    [InlineData("法院當場裁定延長羈押王大明。")]
    [InlineData("檢方聲請羈押王大明並獲法院裁准。")]
    [InlineData("王大明因涉嫌詐欺遭法院裁定羈押確定。")]
    [InlineData("检察院对王大明作出批准逮捕决定。")]
    [InlineData("上海市人民检察院依法对王大明批准逮捕。")]
    public void A_ruling_in_a_plain_form_is_told_as_given(string news) =>
        Assert.Equal(ProcedureState.Granted, Assert.Single(ProcedureTrace.Of(new(news), ["王大明"])).State);

    [Theory]
    [InlineData("檢察官李小文起訴王大明。", "李小文 Bystander, 王大明 Owner")]
    [InlineData("被告李小文遭逮捕，王大明到場。", "李小文 Owner, 王大明 AnotherIsTheOwner")]
    [InlineData("被告李小乞說逮捕王大明。", "李小乞 NameNotSettled, 王大明 Owner")]
    public void A_person_who_is_not_the_one_has_the_reason_from_the_reading(string news, string expected) =>
        Assert.Equal(expected, string.Join(", ", Assert.Single(ProcedureTrace.Of(new(news), ["王大明"])).Candidates.Select(c => $"{c.Name} {c.Standing}")));

    [Theory]
    [InlineData("王男遭逮捕，林女遭起訴。", "逮捕@3 王男遭逮捕@0 [Arrest Stated 王男]", "起訴@9 林女遭起訴@6 [Indictment Stated 林女]")]
    [InlineData("王男遭聲請羈押，法院駁回聲請。", "羈押@5 王男遭聲請羈押@0 [Detention Requested 王男]")]
    [InlineData("王男遭逮捕，另案法院裁定交保。", "逮捕@3 王男遭逮捕@0 [Arrest Stated 王男]", "交保@12 另案法院裁定交保@6 [Bail Stated -]")]
    [InlineData("王男遭逮捕，林女遭逮捕。", "逮捕@3 王男遭逮捕@0 [Arrest Stated 王男]", "逮捕@9 林女遭逮捕@6 [Arrest Stated 林女]")]
    [InlineData("王男遭逮捕，王男遭逮捕。", "逮捕@3 王男遭逮捕@0 [Arrest Stated 王男]", "逮捕@9 王男遭逮捕@6 [Arrest Stated 王男]")]
    [InlineData("法院裁定羈押王大明、被告李小文。", "羈押@4 法院裁定羈押王大明、被告李小文@0 [Detention Stated 王大明,Detention Stated 李小文]")]
    [InlineData("🚓王男遭逮捕。", "逮捕@5 🚓王男遭逮捕@0 [Arrest Stated 王男]")]
    [InlineData("王大明經裁准羈押，當晚送押。", "羈押@6 王大明經裁准羈押@0 [Detention Stated 王大明]", "送押@11 當晚送押@9 [Detention Stated 王大明]")]
    [InlineData("法院裁定羈押王大明、被告李小文，王大明遭羈押。", "羈押@4 法院裁定羈押王大明、被告李小文@0 [Detention Stated 王大明,Detention Stated 李小文]", "羈押@20 王大明遭羈押@16 [Detention Stated 王大明]")]
    public void Each_step_has_its_clause_and_only_the_rows_that_are_surely_its_own(string news, params string[] expected)
    {
        var rows = NewsDigests.ReadDigest(new(news), ["王大明"]).Events;
        Assert.Equal(expected, ProcedureTrace.Of(new(news), ["王大明"]).Select(o =>
            $"{news[o.Trigger.Start..o.Trigger.End]}@{o.Trigger.Start} {news[o.Clause.Start..o.Clause.End]}@{o.Clause.Start} [{string.Join(",", o.Rows.Select(r => $"{rows[r].Type} {rows[r].Certainty} {rows[r].Actor ?? "-"}"))}]"));
    }

    [Fact]
    public void A_row_read_from_a_judgments_order_stands_behind_no_step()
    {
        var news = RulingTexts.OrderedJudgment.Replace("，處有", "，判處有", StringComparison.Ordinal);
        Assert.Equal([NewsEventType.Indictment, NewsEventType.Conviction], NewsDigests.ReadDigest(new(news), ["張文華"]).Events.Select(e => e.Type));
        Assert.Equal(["Indictment 0", "Conviction "], ProcedureTrace.Of(new(news), ["張文華"]).Select(o => $"{o.Type} {string.Join(",", o.Rows)}"));
    }

    [Fact]
    public void A_step_whose_row_the_limit_cut_takes_no_row_of_its_like()
    {
        var told = ProcedureTrace.Of(new(string.Concat(Enumerable.Repeat("王大明遭起訴。", 99)) + "已遭逮捕，亦遭逮捕。"), ["王大明"]);
        Assert.Equal(["99", ""], told.TakeLast(2).Select(o => string.Join(",", o.Rows)));
    }

    [Fact]
    public void An_event_past_the_digests_limit_is_told_as_dropped()
    {
        var told = ProcedureTrace.Of(new(string.Concat(Enumerable.Repeat("王大明遭起訴。", 101))), ["王大明"]);
        Assert.Equal((101, DigestStanding.Kept, DigestStanding.Dropped), (told.Count, told[99].Digest, told[100].Digest));
    }

    [Fact]
    public void Full_width_digits_keep_their_places_in_the_text_as_given()
    {
        const string news = "王大明２０２４年５月遭裁定羈押。";
        var time = Assert.Single(ProcedureTrace.Of(new(news), ["王大明"])).Time!;
        Assert.Equal(("2024年5月", "２０２４年５月"), (time.Text, news[time.Start..time.End]));
    }

    [Theory]
    [InlineData("王大明經裁准羈押，當晚送押。", null, "當晚@9")]
    [InlineData("王大明昨日遭裁定羈押。", "昨日@3")]
    public void A_time_is_told_only_where_the_clause_writes_one(string news, params string?[] expected) =>
        Assert.Equal(expected, ProcedureTrace.Of(new(news), ["王大明"]).Select(o => o.Time is { } time ? $"{time.Text}@{time.Start}" : null));
}
