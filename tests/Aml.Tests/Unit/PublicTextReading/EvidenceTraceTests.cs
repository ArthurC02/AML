using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EvidenceTrace), typeof(NewsDigest))]
public class EvidenceTraceTests
{
    private static List<string> Told(string text) => [.. NewsDigests.Trace(new(text), ["王大明"]).Events
        .Select(e => $"{text[e.Start..e.End]}@{e.Start} {e.Type} {e.Certainty} {People(text, e.Owners)} {e.Basis} {(e.Survivor is { } kept ? $"{kept}" : "-")}")];

    private static string People(string text, IReadOnlyList<TracedPerson> people) =>
        people.Count == 0 ? "?" : string.Join('+', people.Select(p => $"{text[p.Start..p.End]}@{p.Start}"));

    [Fact]
    public void Two_applicants_named_together_have_a_request_each_and_their_own_answer()
    {
        const string text = "王大明與被告李小文聲請交保，法院准予王大明交保，駁回李小文交保之聲請。";

        Assert.Equal(
        [
            "交保@11 Bail Requested 王大明@0+李小文@6 NameBefore 0",
            "交保@21 Bail Stated 王大明@18 NameBefore 1",
            "交保@29 Bail Negated 李小文@26 NameBefore 2",
        ], Told(text));
        Assert.All(NewsDigests.Trace(new(text), ["王大明"]).Events, e => Assert.Equal("王大明@0+李小文@6+王大明@18+李小文@26", People(text, e.Candidates)));
    }

    [Fact]
    public void Who_pays_the_bail_is_a_candidate_and_not_its_person()
    {
        const string text = "被告李小文，為王大明之妻，替王大明以十萬元交保。";

        Assert.Equal(["交保@21 Bail Stated 王大明@14 NameBefore 0"], Told(text));
        Assert.Equal("李小文@2+王大明@7+王大明@14", People(text, Assert.Single(NewsDigests.Trace(new(text), ["王大明"]).Events).Candidates));
    }

    [Fact]
    public void One_spelling_in_two_cases_is_two_occurrences_each_with_the_name_beside_it()
    {
        const string text = "王大明113年3月5日因詐欺案遭檢方起訴。另案王大明108年5月6日因洗錢案遭法院通緝。";

        Assert.Equal(["起訴@18 Indictment Stated 王大明@0 NameBefore 0", "通緝@41 WantedNotice Stated 王大明@23 NameBefore 1"], Told(text));
        Assert.Equal(["王大明@0", "王大明@23"], NewsDigests.Trace(new(text), ["王大明"]).Events.Select(e => People(text, e.Candidates)));
    }

    [Fact]
    public void A_speaker_is_a_bystander_of_what_he_tells_and_quoted_speech_tells_nothing()
    {
        const string text = "王大明表示，李小文遭檢方起訴。", quoted = "王大明表示：「李小文已遭起訴。」";

        Assert.Equal(["起訴@12 Indictment Stated 李小文@6 NameBefore 0"], Told(text));
        Assert.Equal([PersonStanding.Bystander, PersonStanding.MayOwn], NewsDigests.Trace(new(text), ["王大明"]).Events[0].Candidates.Select(c => c.Standing));
        Assert.Empty(Told(quoted));
    }

    [Fact]
    public void A_repetition_in_the_sentence_points_to_the_first_and_one_in_another_sentence_has_the_same_text()
    {
        const string text = "王大明遭檢方起訴，王大明遭檢方起訴。王大明遭檢方起訴。王大明遭檢方起訴。";

        Assert.Equal(
        [
            "起訴@6 Indictment Stated 王大明@0 NameBefore 0", "起訴@15 Indictment Stated 王大明@9 NameBefore 0",
            "起訴@24 Indictment Stated 王大明@18 NameBefore 2", "起訴@33 Indictment Stated 王大明@27 NameBefore 3",
        ], Told(text));
        Assert.Equal(["王大明遭檢方起訴", "王大明遭檢方起訴"], NewsDigests.Trace(new(text), ["王大明"]).Events.Skip(2).Select(e => text[e.SentenceStart..e.SentenceEnd]));
    }

    [Fact]
    public void What_a_judgment_s_order_replaces_has_no_survivor()
    {
        const string text = "臺灣臺北地方法院刑事判決\n被告 王大明\n被告 李小文\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n王大明犯詐欺取財罪，處有期徒刑一年。\n李小文無罪。\n理 由\n一、被告坦承犯行。";

        Assert.Equal(
        [
            "提起公訴@41 Indictment Stated ? SomebodyElseBetween -",
            "王大明犯詐欺取財罪，處有期徒刑一年@58 Conviction Stated 王大明@16 CourtOrder 1",
            "李小文無罪@77 Acquittal Stated 李小文@23 CourtOrder 2",
        ], Told(text));
    }

    [Theory]
    [InlineData(98, "王大明", "Bail 王大明+李小文")]
    [InlineData(99, "王大明", "Bail 王大明")]
    [InlineData(100, "王大明", "Indictment 王大明")]
    [InlineData(98, null, "Bail 王大明+李小文")]
    [InlineData(99, null, "Bail 王大明")]
    [InlineData(100, null, "Indictment 王大明")]
    public void An_owner_past_the_digest_s_last_event_is_not_among_the_kept(int before, string? profileName, string last)
    {
        var text = string.Concat(Enumerable.Repeat("被告王大明遭檢方起訴。", before)) + "王大明與被告李小文聲請交保。";
        IReadOnlyList<string> names = profileName is null ? [] : [profileName];

        var events = NewsDigests.Trace(new(text), names).Events;

        Assert.Equal(last, $"{events[^1].Type} {string.Join('+', events[^1].KeptOwners.Select(o => text[o.Start..o.End]))}");
        Assert.Equal(NewsDigests.ReadDigest(new(text), names).Events.Count, events.Sum(e => e.KeptOwners.Count));
    }

    [Theory]
    [InlineData("王大明犯下強盜案，一審遭判處五年徒刑。", "王大明@0 OnlyPersonBefore")]
    [InlineData("王大明遭起訴，隨後遭羈押。", "王大明@0 StepBefore")]
    [InlineData("檢方起訴王大明。", "王大明@4 NameAfter")]
    [InlineData("警方昨日搜索公司。", "? NoForm")]
    [InlineData("嫌犯遭逮捕，隨後遭羈押。", "? StepOfSomebodyUnread")]
    [InlineData("王大明報案後，友人到案，隨後遭羈押。", "? SomebodyElseBetween")]
    [InlineData("王大明與被告李小華合夥，一審遭判處五年徒刑。", "? NotOnePersonBefore")]
    [InlineData("一審遭判處五年徒刑。", "? NobodyBefore")]
    public void The_basis_says_why_an_event_has_its_person_or_none(string text, string because) =>
        Assert.Contains($" Stated {because} ", Told(text)[^1], StringComparison.Ordinal);

    [Fact]
    public void Spans_are_of_the_text_as_given_when_it_is_folded_for_reading() =>
        Assert.Equal(["起诉@9 Indictment Stated 王大明@3 NameBefore 0"], Told("Ａ１，王大明遭检方起诉。"));
}
