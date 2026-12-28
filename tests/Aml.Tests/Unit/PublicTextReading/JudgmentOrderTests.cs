using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest), typeof(JudgmentOrder))]
public class JudgmentOrderTests
{
    private const string Two = "被告 張文華\n被告 李志強", One = "被告 張文華";

    private static string Judgment(string parties, string order, string closing = "") =>
        $"臺灣臺北地方法院刑事判決\n114年度訴字第1號\n公訴人 臺灣臺北地方檢察署檢察官\n{parties}\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n{order}\n理 由\n一、被告坦承犯行。{closing}";

    private static List<string> Told(string text) =>
        [.. Digest(text, "張文華").Events.Select(e => $"{e.Actor ?? "?"} {e.Type} {string.Join('、', e.Offences)} {e.Penalty}".TrimEnd())];

    [Fact]
    public void An_order_gives_each_defendant_his_own_outcome_with_the_court_the_date_and_the_sentence()
    {
        var events = Digest(Judgment(Two, "張文華犯詐欺取財罪，處有期徒刑一年。\n李志強無罪。", "\n中 華 民 國 114 年 5 月 6 日\n刑事第一庭 法官 陳大同"), "張文華").Events;

        Assert.Equal(
        [
            (NewsEventType.Conviction, "張文華", "有期徒刑一年", "張文華犯詐欺取財罪，處有期徒刑一年"),
            (NewsEventType.Acquittal, "李志強", null, "李志強無罪"),
        ], events.Select(e => (e.Type, e.Actor, e.Penalty, e.Quote)));
        Assert.All(events, e => Assert.Equal((NewsCertainty.Stated, NewsSource.Court, "臺灣臺北地方法院", "2025-05-06"), (e.Certainty, e.Source, e.Agency, e.DateValue?.ToString())));
        Assert.Equal(["詐欺取財罪", "FRAUD"], events[0].Offences.Concat(events[0].OffenceCategories));
    }

    [Theory]
    [InlineData("張文華無罪，李志強犯詐欺取財罪，處有期徒刑一年。", "張文華 Acquittal|李志強 Conviction 詐欺取財罪 有期徒刑一年")]
    [InlineData("張文華、李志強均無罪。", "張文華 Acquittal|李志強 Acquittal")]
    [InlineData("張文華犯洗錢罪，處有期徒刑捌月，併科罰金新臺幣30,000元，罰金如易服勞役，以新臺幣一千元折算一日。", "張文華 Conviction 洗錢罪 有期徒刑捌月，併科罰金新臺幣30,000元")]
    [InlineData("張文華犯詐欺取財罪，共二罪，各處有期徒刑六月，應執行有期徒刑十月，其餘被訴部分無罪。", "張文華 Conviction 詐欺取財罪 有期徒刑六月，應執行有期徒刑十月|張文華 Acquittal")]
    [InlineData("張文華無罪，陳小同犯詐欺取財罪，處有期徒刑一年。", "張文華 Acquittal|? Conviction 詐欺取財罪 有期徒刑一年")]
    [InlineData("張文華無罪部分，檢察官上訴駁回。", "張文華 Acquittal")]
    public void A_sentence_of_the_order_is_told_only_of_whom_it_names(string order, string told) =>
        Assert.Equal(told.Split('|'), Told(Judgment(Two, order)).Where(t => !t.Contains("Appeal", StringComparison.Ordinal) && !t.Contains("Fine", StringComparison.Ordinal)));

    [Theory]
    [InlineData("上訴駁回。")]
    [InlineData("本件公訴不受理。")]
    [InlineData("原判決關於張文華處有期徒刑部分撤銷。")]
    [InlineData("原判決關於李志強沒收部分、張文華無罪部分均撤銷。")]
    public void An_order_that_decides_nobody_s_guilt_gives_no_outcome_and_keeps_the_prosecution(string order)
    {
        var events = Digest(Judgment(Two, order), "張文華").Events;

        Assert.DoesNotContain(events, e => e.Type is NewsEventType.Conviction or NewsEventType.Acquittal);
        Assert.Contains(events, e => e is { Type: NewsEventType.Indictment, ActorBlank: NewsActorBlank.Unresolved });
    }

    [Fact]
    public void A_bare_defendant_is_the_only_one_listed_and_nobody_among_several()
    {
        Assert.Equal(["張文華 Acquittal 詐欺"], Told(Judgment(One, "被告無罪。")));
        Assert.Equal(["? Indictment 詐欺", "? Acquittal"], Told(Judgment(Two, "被告無罪。")));
    }

    [Theory]
    [InlineData("告訴人 張文華\n被告 李志強", "李志強對張文華犯傷害罪，處有期徒刑六月。", "李志強 Conviction 傷害罪 有期徒刑六月")]
    [InlineData("被告 李志強\n選任辯護人 張文華律師", "李志強無罪。", "李志強 Acquittal 詐欺")]
    public void A_namesake_who_is_no_defendant_is_given_no_outcome(string parties, string order, string told) =>
        Assert.Equal([told], Told(Judgment(parties, order)));

    [Fact]
    public void A_name_the_order_sentences_without_its_being_listed_stays_unresolved() =>
        Assert.Equal(["? Indictment 詐欺", "? Conviction 詐欺取財罪 有期徒刑一年"], Told(Judgment("被告 李志強", "張文華犯詐欺取財罪，處有期徒刑一年。")));
}
