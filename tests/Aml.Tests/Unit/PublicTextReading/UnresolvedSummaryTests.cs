using Aml.Core.PublicTextReading.Digest;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class UnresolvedSummaryTests
{
    private const string Heading = "對象待核，請看原文：";

    [Theory]
    [InlineData("他遭聲請羈押，法院裁定不予羈押，以十萬元交保。", "聲請羈押（僅聲請，非裁定）、未羈押（報導載明駁回或不准）、交保或釋放（十萬元）「他遭聲請羈押，法院裁定不予羈押，以十萬元交保」")]
    [InlineData("他遭声请羁押，法院裁定不予羁押，以十万元交保。", "聲請羈押（僅聲請，非裁定）、未羈押（報導載明駁回或不准）、交保或釋放（十万元）「他遭声请羁押，法院裁定不予羁押，以十万元交保」")]
    public void The_events_of_one_sentence_share_its_quote(string news, string expected)
    {
        var d = Digest(news);
        Assert.Equal($"{Heading}{expected}[S2]。", d.Summary[^1]);
        Assert.Equal(3, d.Events.Count);
    }

    [Theory]
    [InlineData("他遭逮捕並起訴。他遭逮捕並起訴。", "他遭逮捕並起訴", 4)]
    [InlineData("他遭逮捕並起訴。後來他遭逮捕並起訴。", "他遭逮捕並起訴", 2)]
    [InlineData("他遭逮捕並以１０萬元交保。他遭逮捕並以10萬元交保。", "他遭逮捕並以10萬元交保", 4)]
    [InlineData("他遭逮捕並以１０萬元交保。", "他遭逮捕並以１０萬元交保", 1)]
    public void A_sentence_is_quoted_for_each_event_only_where_its_words_stand_twice_in_the_text_as_read(string news, string quote, int times) =>
        Assert.Equal(times, Digest(news).Summary[^1].Split($"「{quote}」").Length - 1);

    [Fact]
    public void Words_that_overlap_themselves_stand_twice() =>
        Assert.Equal(2, Told("甲乙甲乙甲", "甲乙甲", "甲乙甲").Split("「甲乙甲」").Length - 1);

    [Theory]
    [InlineData("")]
    [InlineData("不在原文")]
    [InlineData("甲乙…")]
    public void A_quote_that_is_empty_not_in_the_text_or_cut_joins_nothing(string quote) =>
        Assert.Equal(2, Told("甲乙…丙", quote, quote).Split($"「{quote}」").Length - 1);

    [Fact]
    public void An_event_with_a_person_is_never_joined_to_one_without()
    {
        var pending = Digest("他遭起訴。").Events[0] with { Quote = "甲乙" };
        var summary = new NewsDigestReading([], [pending with { Actor = "王大明", ActorBlank = null }, pending]).Cite(News("甲乙丙"), "S2").Summary;
        Assert.Equal(["王大明：起訴[S2]。", $"{Heading}起訴「甲乙」[S2]。"], summary.Skip(1));
    }

    [Fact]
    public void Eight_quotes_are_shown_and_the_events_left_out_are_counted()
    {
        var quotes = "甲乙丙丁戊己庚辛壬癸".Select(c => c.ToString()).ToList();
        string[] told = [quotes[0], quotes[0], .. quotes, quotes[^1]];
        var said = Told(string.Concat(quotes), told);
        Assert.StartsWith($"{Heading}起訴、起訴、起訴「甲」；起訴「乙」；", said, StringComparison.Ordinal);
        Assert.EndsWith("；起訴「辛」；另有 3 項事件對象待核，見本則新聞的事件清單[S2]。", said, StringComparison.Ordinal);
    }

    [Fact]
    public void Eight_quotes_leave_nothing_to_count() =>
        Assert.EndsWith("；起訴「辛」[S2]。", Told("甲乙丙丁戊己庚辛", "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛"), StringComparison.Ordinal);

    private static string Told(string text, params string[] quotes)
    {
        var pending = Digest("他遭起訴。").Events[0];
        var digest = new NewsDigestReading([], [.. quotes.Select(q => pending with { Quote = q })]).Cite(News(text), "S2");
        Assert.Equal(quotes, digest.Events.Select(e => e.Quote));
        return digest.Summary[^1];
    }
}
