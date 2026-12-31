using Aml.Core.PublicTextReading.Digest;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(UnresolvedQuote))]
public sealed class UnresolvedQuoteTests
{
    [Theory]
    [InlineData("前文。他遭逮捕並以１０萬元交保。", "0,1 他遭逮捕並以１０萬元交保@3-15", "他遭逮捕並以10萬元交保", "他遭逮捕並以１０萬元交保")]
    [InlineData("𠮷野家報導。他遭起訴。", "0 他遭起訴@7-11", "他遭起訴")]
    [InlineData("甲乙丙", "0 甲乙@0-2|1 丙@2-3|2 甲@0-1", "甲乙", "丙", "甲")]
    [InlineData("甲乙。甲丙。", "0,2 甲乙@0-2|1 甲丙@3-5", "甲乙", "甲丙", "甲乙")]
    [InlineData("甲１。甲1。", "0|1", "甲1", "甲1")]
    [InlineData("甲乙…丙", "0|1", "甲乙…", "甲乙…")]
    [InlineData("甲乙", "0|1", "不在原文", "不在原文")]
    [InlineData("甲乙", "0|1", "", "")]
    public void Events_are_joined_only_at_the_one_place_their_quote_stands(string text, string expected, params string[] quotes)
    {
        var pending = Digest("他遭起訴。").Events[0];
        Assert.Equal(expected, Told([.. quotes.Select(q => pending with { Quote = q })], text));
    }

    [Fact]
    public void An_event_with_a_person_is_left_out_and_the_rows_keep_their_numbers()
    {
        var pending = Digest("他遭起訴。").Events[0];
        Assert.Equal("1 他遭起訴@0-4", Told([pending with { Actor = "王大明", ActorBlank = null }, pending], "他遭起訴。"));
    }

    private static string Told(IReadOnlyList<NewsEvent> events, string text) =>
        string.Join("|", UnresolvedQuote.In(events, text).Select(q => string.Join(",", q.Rows) + (q.Place is { } p ? $" {p.Text}@{p.Start}-{p.End}" : "")));
}
