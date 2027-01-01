using System.Text.Json;
using Aml.Core.PublicTextReading.Digest;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ReviewPassage))]
public sealed class ReviewPassageTests
{
    [Theory]
    [InlineData(90, "0-102[0@0-1 1@91-102]")]
    [InlineData(91, "0-31[0@0-1]|62-103[1@92-103]")]
    public void Quotes_whose_margins_are_at_most_one_margin_apart_share_a_passage(int gap, string expected) =>
        Assert.Equal(expected, Told("甲" + new string('。', gap) + "乙乙乙乙乙乙乙乙乙乙乙", "甲", "乙乙乙乙乙乙乙乙乙乙乙"));

    [Theory]
    [InlineData(180, "0-420[0@0-180 1@240-420]")]
    [InlineData(181, "0-210[0@0-180]|210-421[1@240-421]")]
    public void Quotes_that_span_at_most_four_hundred_and_twenty_share_a_passage(int second, string expected) =>
        Assert.Equal(expected, Told(new string('甲', 180) + Dots(60) + new string('乙', second), new string('甲', 180), new string('乙', second)));

    [Fact]
    public void The_span_is_counted_from_the_first_quote_of_the_passage() =>
        Assert.Equal("0-397[0@0-1 1@61-62 2@122-123 3@183-184 4@244-245 5@305-306 6@366-367]|397-428[7@427-428]",
            Told(string.Join(Dots(60), "甲乙丙丁戊己庚辛".ToCharArray()), "甲", "乙", "丙", "丁", "戊", "己", "庚", "辛"));

    [Theory]
    [InlineData("甲乙丙丁戊", "0-5[0@0-4 1@1-3 2@2-5]", "甲乙丙丁", "乙丙", "丙丁戊")]
    [InlineData("甲乙丙丁戊", "0-5[1@0-2 0@0-4]", "甲乙丙丁", "甲乙")]
    [InlineData("甲乙。甲丙。", "0-6[0,2@0-2 1@3-5]", "甲乙", "甲丙", "甲乙")]
    public void Quotes_that_overlap_or_repeat_an_event_keep_a_link_each(string text, string expected, params string[] quotes) =>
        Assert.Equal(expected, Told(text, quotes));

    [Fact]
    public void A_quote_after_one_that_holds_the_last_is_measured_from_the_longer_end()
    {
        var text = new string('甲', 40) + "乙" + new string('丙', 40) + Dots(60) + "丁";
        Assert.Equal("0-142[0@0-81 1@40-41 2@141-142]", Told(text, text[..81], "乙", "丁"));
    }

    [Fact]
    public void The_margin_is_thirty_and_never_splits_a_character()
    {
        Assert.Equal("10-71[0@40-41]", Told($"{Dots(40)}甲{Dots(40)}", "甲"));
        Assert.Equal("2-32[0@31-32]", Told($"😀{Dots(29)}甲", "甲"));
        Assert.Equal("0-30[0@0-1]", Told($"甲{Dots(29)}😀", "甲"));
    }

    [Theory]
    [InlineData("甲乙。甲乙。", "[0]甲乙|[1]甲乙", "甲乙", "甲乙")]
    [InlineData("甲乙…丙", "[0]甲乙…", "甲乙…")]
    [InlineData("甲乙", "0-2[1@0-1]|[0]不在原文|[2]", "不在原文", "甲", "")]
    public void A_quote_without_one_place_stays_alone_and_is_given_no_offset(string text, string expected, params string[] quotes) =>
        Assert.Equal(expected, Told(text, quotes));

    [Fact]
    public void Every_event_past_the_eight_quotes_of_the_summary_is_in_one_passage()
    {
        string[] quotes = [.. "甲乙丙丁戊己庚辛壬癸".Select(c => c.ToString()), "不在原文"];
        var passages = Cited(string.Join(Dots(91), quotes.Take(10)), quotes).UnresolvedPassages!;
        Assert.Equal(11, passages.Count);
        Assert.Equal(Enumerable.Range(0, 11), passages.SelectMany(p => p.Quotes).SelectMany(q => q.Events));
    }

    [Fact]
    public void Two_people_in_one_passage_keep_their_own_links_and_neither_event_gets_an_actor_or_a_state()
    {
        const string news = "張文華的友人遭逮捕。林志成的胞弟遭聲請羈押。";
        var digest = Digest(news, "張文華");
        var passage = Assert.Single(digest.UnresolvedPassages!);
        Assert.Equal((news, 0, 22), (passage.Text, passage.Start, passage.End));
        Assert.Equal(["0 張文華的友人遭逮捕", "1 林志成的胞弟遭聲請羈押"], passage.Quotes.Select(q => $"{string.Join(",", q.Events)} {news[q.Start!.Value..q.End!.Value]}"));
        Assert.Equal([" Arrest Stated ", " Detention Requested "], digest.Events.Select(Row));
    }

    [Fact]
    public void An_article_read_without_such_an_event_has_none_and_one_not_read_says_nothing()
    {
        Assert.Empty(Digest("檢方起訴王大明。").UnresolvedPassages!);
        Assert.Null(NewsDigest.Unread(News("他遭起訴。"), "S2", UnreadNews.Pending).UnresolvedPassages);
    }

    [Fact]
    public void A_digest_stored_before_the_passages_still_loads()
    {
        var old = JsonSerializer.Serialize(Digest("他遭起訴。") with { UnresolvedPassages = null }, AmlJson.Options);
        Assert.DoesNotContain("unresolvedPassages", old, StringComparison.Ordinal);
        var loaded = JsonSerializer.Deserialize<NewsDigest>(old, AmlJson.Options)!;
        Assert.Null(loaded.UnresolvedPassages);
        Assert.Equal(old, JsonSerializer.Serialize(loaded, AmlJson.Options));
    }

    private static string Dots(int count) => new('。', count);

    private static NewsDigest Cited(string text, params string[] quotes)
    {
        var pending = Digest("他遭起訴。").Events[0];
        return new NewsDigestReading([], [.. quotes.Select(q => pending with { Quote = q })]).Cite(News(text), "S2");
    }

    private static string Told(string text, params string[] quotes)
    {
        var passages = Cited(text, quotes).UnresolvedPassages!;
        Assert.All(passages.Where(p => p.Start is not null), p => Assert.Equal(text[p.Start!.Value..p.End!.Value], p.Text));
        return string.Join("|", passages.Select(p => p.Start is null ? $"[{string.Join(",", p.Quotes.Single().Events)}]{p.Text}{p.Quotes.Single().Start}"
            : $"{p.Start}-{p.End}[{string.Join(" ", p.Quotes.Select(q => $"{string.Join(",", q.Events)}@{q.Start}-{q.End}"))}]"));
    }
}
