using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;
using static Aml.Tests.Unit.PublicTextReading.EventOwnerTests;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class DetentionDecisionTests
{
    private const string Joint = "王大明、陳小華涉嫌詐欺，遭檢方聲請羈押。";
    private const string Asked = "陳小華：聲請羈押（僅聲請，非裁定）";

    [Theory]
    [InlineData(Joint, "", "")]
    [InlineData(Joint + "法院裁定王大明羈押禁見，陳小華不予羈押，以10萬元交保。", "王大明：羈押", "陳小華：未羈押；交保或釋放")]
    [InlineData(Joint + "法院裁定陳小華不予羈押，以10萬元交保，王大明羈押禁見。", "王大明：羈押", "陳小華：未羈押；交保或釋放")]
    [InlineData(Joint + "法院裁定王大明羈押禁見，陳小華以10萬元交保。", "王大明：羈押", "陳小華：交保或釋放")]
    [InlineData("法院裁定王大明羈押禁見。另案被告陳小華遭聲請羈押，法院駁回聲請，陳小華不予羈押。", "王大明：羈押", Asked + "；未羈押")]
    public void Each_decision_stays_with_the_person_of_its_clause(string news, string detained, string other)
    {
        var digest = Digest(news);
        Assert.Equal([detained, other], [Decisions(digest, "王大明"), Decisions(digest, "陳小華")]);
    }

    private static string Decisions(NewsDigest digest, string person)
    {
        var line = digest.Summary.SingleOrDefault(l => l.StartsWith(person + "：", StringComparison.Ordinal)) ?? "";
        Assert.Equal(line.Length > 0, digest.Events.Any(e => e.Actor == person));
        return line.Replace("[S2]。", "").Replace("（詐欺）", "").Replace("（10萬元）", "");
    }

    private const string Request = "檢方向法院聲請羈押被告王大明及被告李小文。";
    private const string RequestSimplified = "检方向法院声请羁押被告王大明及被告李小文。";

    [Theory]
    [InlineData(Request + "法院裁定羈押被告A，法院駁回對被告B的羈押聲請，法院裁定被告B以十萬元交保。", "十萬元")]
    [InlineData(RequestSimplified + "法院裁定羁押被告A，法院驳回对被告B的羁押声请，法院裁定被告B以十万元交保。", "十万元")]
    [InlineData(Request + "法院裁定羁押被告A，法院驳回對被告B的羁押聲請，法院裁定被告B以十万元交保。", "十万元")]
    public void Bail_money_stays_with_the_person_and_the_procedure_of_its_clause(string news, string amount)
    {
        foreach (var (a, b) in new[] { ("王大明", "李小文"), ("李小文", "王大明") })
            foreach (var profile in new[] { "", a, b })
                Assert.Equal([$"{a} Detention Stated ", $"{b} Detention Negated ", $"{b} Bail Stated {amount}"], Ruled(news.Replace("A", a).Replace("B", b), profile));
    }

    [Theory]
    [InlineData("被告A以五萬元交保，被告B以十萬元交保。", "A Bail Stated 五萬元|B Bail Stated 十萬元")]
    [InlineData("法院裁定羈押被告A，裁定被告B以十萬元交保。", "A Detention Stated |B Bail Stated 十萬元")]
    [InlineData("法院裁定羁押被告A，裁定被告B以十万元交保。", "A Detention Stated |B Bail Stated 十万元")]
    [InlineData("法院裁定羈押被告A，駁回檢方對被告B的羈押聲請，涉詐欺500萬元。", "A Detention Stated |B Detention Negated 500萬元")]
    [InlineData("法院裁定被告A交保，裁定羈押被告B。", "A Bail Stated |B Detention Stated ")]
    [InlineData("檢方起訴被告A，法院判處被告B，有期徒刑三年。", "A Indictment Stated |B Conviction Stated ")]
    [InlineData("被告A遭裁定羈押，後以十萬元交保。", "A Detention Stated |A Bail Stated 十萬元")]
    [InlineData("法院裁定羈押被告A。被告A已送往看守所執行羈押。", "A Detention Stated |A Detention Stated ")]
    [InlineData("法院裁定羈押被告A。另案被告A以十萬元交保。", "A Detention Stated |A Bail Stated 十萬元")]
    public void Each_procedure_and_amount_stays_with_the_person_of_its_clause(string news, string expected)
    {
        foreach (var (a, b) in new[] { ("王大明", "李小文"), ("陳小華", "王大明") })
            foreach (var profile in new[] { "", a, b })
                Assert.Equal(expected.Replace("A ", a + " ").Replace("B ", b + " "), string.Join("|", Ruled(news.Replace("A", a).Replace("B", b), profile)));
    }

    [Theory]
    [InlineData("📄被告王大明以十万元交保。", "被告李小文以十萬元交保。", "十万元|十萬元")]
    [InlineData("法院驳回对被告王大明的羁押声请。", "法院駁回對被告李小文的羈押聲請。", "|")]
    public void Each_event_quotes_its_own_sentence_as_the_source_writes_it(string first, string second, string amounts)
    {
        foreach (var profile in new[] { "", "王大明", "李小文" })
        {
            var events = NewsDigests.ReadDigest(new(first + second), [profile]).Events;
            Assert.Equal([("王大明", first), ("李小文", second)], events.Select(e => (e.Actor, e.Quote + "。")));
            Assert.Equal(amounts, string.Join("|", events.Select(e => e.Amount)));
        }
    }

    [Theory]
    [InlineData("法院裁定被告王大明交保，金額十萬元。", "Bail 十萬元")]
    [InlineData("法院裁定被告王大明以十萬元交保，並限制出境。", "Bail 十萬元")]
    [InlineData("法院裁定被告王大明停止羈押，以十萬元交保。", "Bail 十萬元")]
    [InlineData("法院裁定被告王大明以1,000,000元交保。", "Bail 1,000,000元")]
    [InlineData("法院裁定被告王大明不予羈押，以十萬元交保。", "Detention -/Bail 十萬元")]
    [InlineData("檢方聲請羈押被告王大明，被告王大明繳納十萬元，獲准交保。", "Detention -/Bail 十萬元")]
    [InlineData("被告王大明遭起訴，不法所得三百萬元，法院裁定交保。", "Indictment 三百萬元/Bail -")]
    [InlineData("被告王大明不法所得三百萬元，遭起訴。", "Indictment 三百萬元")]
    [InlineData("被告王大明遭起訴，被告李小文不法所得三百萬元。", "Indictment -")]
    [InlineData("被告王大明遭起訴，被告陳小華涉嫌詐欺1,000萬元。", "Indictment -")]
    [InlineData("被告王大明遭起訴，涉嫌詐欺1,000萬元。", "Indictment 1,000萬元")]
    [InlineData("李姓男子涉款300萬元，繳納十萬元，被告王大明被判處有期徒刑三年。", "Conviction -")]
    [InlineData("李姓男子涉款300萬元，涉詐欺500萬元，被告王大明被聲請羈押。", "Detention -")]
    [InlineData("李姓男子涉款300萬元，繳納十萬元，被告王大明獲准交保。", "Bail -")]
    [InlineData("家屬籌十萬元，被告王大明獲准交保。", "Bail 十萬元")]
    [InlineData("裁定羈押被告王大明，被害人陳小華損失300萬元。", "Detention -")]
    [InlineData("裁定羈押被告王大明，被害人損失300萬元。", "Detention -")]
    [InlineData("裁定羈押被告王大明，甲涉款300萬元。", "Detention -")]
    [InlineData("裁定羈押被告王大明，兩人涉款300萬元。", "Detention -")]
    [InlineData("裁定羈押被告王大明，李姓男子在場，金額300萬元。", "Detention -")]
    [InlineData("法院裁定羈押被告王大明，另裁定被告陳小華以十萬元交保，被告王大明另涉詐欺1,000萬元。", "Detention 1,000萬元/Bail 十萬元")]
    [InlineData("裁定被告陳小華交保，被告王大明被判處有期徒刑三年，保證金十萬元。", "Bail -/Conviction -")]
    [InlineData("被告王大明被聲請羈押，保證金十萬元，法院駁回被告陳小華羈押聲請。", "Detention -/Detention -")]
    [InlineData("被告王大明遭起訴，某男子涉款300萬元。", "Indictment -")]
    [InlineData("被告王大明遭起訴，另一名男子涉款300萬元。", "Indictment -")]
    [InlineData("被告王大明遭起訴，被騙1,000萬元的被害人指稱。", "Indictment -")]
    [InlineData("被告王大明遭起诉，另一名男子涉款300万元。", "Indictment -")]
    [InlineData("被告王大明遭起訴，該名男子涉款300萬元。", "Indictment 300萬元")]
    [InlineData("李姓男子涉款300萬元，交保。", "Bail -")]
    [InlineData("被告王大明不法所得300萬元，獲准交保。", "Bail -")]
    [InlineData("被告王大明獲准交保，涉嫌詐欺300萬元。", "Bail -")]
    [InlineData("法院裁定被告王大明交保，十萬元。", "Bail 十萬元")]
    [InlineData("法院裁定被告王大明交保，保證金十萬元。", "Bail 十萬元")]
    public void An_amount_in_a_clause_without_a_procedure_goes_only_to_the_person_it_speaks_of(string news, string expected) =>
        Assert.Equal(expected, string.Join("/", Digest(news).Events.Select(e => $"{e.Type} {e.Amount ?? "-"}")));

    [Theory]
    [InlineData("王大明、陳小華遭檢方聲請羈押。")]
    [InlineData("檢方聲請羈押王大明、被告陳小華。")]
    public void A_joint_request_is_each_ones_and_is_no_grant(string news) =>
        Assert.Equal([("王大明", NewsCertainty.Requested), ("陳小華", NewsCertainty.Requested)], Digest(news).Events.Select(e => (e.Actor, e.Certainty)));

    [Theory]
    [InlineData("法院駁回對被告陳小華的羈押聲請。", NewsCertainty.Negated)]
    [InlineData("法院驳回对被告陈小华的羁押声请。", NewsCertainty.Negated)]
    [InlineData("法院驳回對被告陳小華的羈押声請。", NewsCertainty.Negated)]
    [InlineData("法官認為沒有羈押必要，駁回檢方對陳小華的聲押。", NewsCertainty.Negated)]
    [InlineData("被告陳小華的羈押聲請遭法院駁回。", NewsCertainty.Negated)]
    [InlineData("家屬盼交保，被告陳小華的羈押聲請未獲准。", NewsCertainty.Negated)]
    [InlineData("法院並未駁回對被告陳小華的羈押聲請。", NewsCertainty.Requested)]
    [InlineData("法院并未驳回对被告陈小华的羁押声请。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的羈押聲請未遭駁回。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的羈押聲請並未遭法院駁回。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的羈押聲請沒有被臺北地院駁回。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的羈押聲請並未遭臺灣高等法院駁回。", NewsCertainty.Requested)]
    [InlineData("法院認為對陳小華的羈押聲請無理由駁回。", NewsCertainty.Negated)]
    [InlineData("法院認為無理由，駁回對陳小華的羈押聲請。", NewsCertainty.Negated)]
    [InlineData("被告陳小華未到庭，法院駁回羈押聲請。", NewsCertainty.Negated)]
    [InlineData("法院是否駁回對被告陳小華的羈押聲請仍待釐清。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的辯護人盼法院駁回羈押聲請。", NewsCertainty.Requested)]
    [InlineData("被告陳小華的辯護人請求法官駁回羈押聲請。", NewsCertainty.Hedged)]
    public void A_request_is_refused_only_where_the_text_says_the_court_refused_it(string news, NewsCertainty certainty) =>
        Assert.Equal([certainty], Digest(news, "陳小華").Events.Where(e => e.Type == NewsEventType.Detention).Select(e => e.Certainty).Distinct());
}
