using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Infra.Html;

namespace Aml.Tests.Unit.PublicText;

[Collection("Wall-clock bounded tests")]
public class NewsDigestWallClockTests
{
    private static NewsDigest Digest(string text, params string[] names) =>
        NewsDigests.Build(new NewsItem("1", "d1", "測試新聞", "某報", null, text), names.Length > 0 ? names : ["王大明"], "S2")!;

    [Theory]
    [InlineData("digits")]
    [InlineData("clauses")]
    [InlineData("anonymised")]
    [InlineData("triggers")]
    public void Hostile_text_is_read_in_bounded_time(string shape)
    {
        var news = shape switch
        {
            "digits" => "搜索" + new string('1', 2_000_000),
            "clauses" => string.Concat(Enumerable.Repeat("，搜索" + new string('洗', 20_000), 100)),
            "anonymised" => string.Concat(Enumerable.Repeat("王男、", 1_000_000)),
            _ => string.Concat(Enumerable.Repeat("王大明遭起訴，", 300_000)),
        };
        var started = ThreadTime.Now;
        Digest(news);
        // Quadratic reading of two million characters would take hours.
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(15), $"{shape} took {took} of processor time");
    }

    [Fact]
    public void A_long_text_is_read_in_linear_time_with_capped_lists()
    {
        var started = ThreadTime.Now;
        var d = Digest(string.Concat(Enumerable.Repeat("王大明遭起訴，李四遭羈押。被告張三被判處有期徒刑1年。", 20_000)) + new string('「', 100_000));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(5), $"took {took} of processor time");
        Assert.Equal(100, d.Events.Count);
        Assert.True(d.People.Count <= 50);
    }
}
