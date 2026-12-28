using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ArticlePassages))]
public class ArticlePassagesTests
{
    private static string Of(string text)
    {
        var news = new NewsText(text);
        var digest = NewsDigests.ReadDigest(news, ["張文華"]);
        return ArticlePassages.Of([new(news, digest.People, digest.Events)]);
    }

    [Fact]
    public void A_short_article_goes_whole()
    {
        var text = "標題\n" + new string('甲', ArticlePassages.MaxChars - 3);

        Assert.Equal(text, Of(text));
    }

    [Fact]
    public void Of_a_long_article_the_title_and_the_sentences_about_persons_and_events_go_first_in_the_text_s_order()
    {
        var filler = string.Concat(Enumerable.Range(1000, 500).Select(i => $"第{i}句與本案無關。"));

        var passages = Of($"某某詐欺案\n{filler}他以假投資行騙。檢方起訴張文華。款項匯至海外。{filler}");

        Assert.StartsWith("某某詐欺案\n第1000句與本案無關。", passages, StringComparison.Ordinal);
        Assert.Contains("\n…\n他以假投資行騙。檢方起訴張文華。款項匯至海外。", passages, StringComparison.Ordinal);
        Assert.InRange(passages.Replace("\n…\n", "", StringComparison.Ordinal).Length, ArticlePassages.MaxChars - 20, ArticlePassages.MaxChars);
    }

    [Fact]
    public void A_text_that_is_one_long_sentence_is_cut() => Assert.Equal(ArticlePassages.MaxChars, Of(new string('甲', 9000)).Length);
}
