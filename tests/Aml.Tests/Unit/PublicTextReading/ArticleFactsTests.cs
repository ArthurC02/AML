using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.Digest.ArticleFactDrop;
using static Aml.Core.PublicTextReading.Digest.ArticleFactKind;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ArticleFacts))]
public class ArticleFactsTests
{
    private const string Told = "張文華自民國112年3月起，在新北市板橋區以保證獲利招攬民眾，再將款項轉匯至海外帳戶";
    private const string Article = "臺北地檢署今天依詐欺罪起訴張文華。" + Told + "。";

    private static ArticleFactsReading Read(string text, params ArticleFactClaim[] claims) => ArticleFacts.Read(new NewsText(text), claims, "v");

    [Theory]
    [InlineData(DeedMethod, "以高利誘騙他人投資", NotInText)]
    [InlineData(DeedMethod, "將款項轉匯至境外帳戶", NotInText)]
    [InlineData(DeedMethod, "起訴張文華。張文華自民國", NotInText)]
    [InlineData(DeedMethod, "款", NotInText)]
    [InlineData(DeedMethod, "", NotInText)]
    [InlineData(DeedPlace, "臺北", AgencyPlace)]
    [InlineData(DeedPlace, "臺北地檢署", AgencyPlace)]
    [InlineData(DeedDate, "民國113年3月", NotInText)]
    public void A_piece_no_sentence_of_the_article_tells_is_dropped_and_counted(ArticleFactKind kind, string piece, ArticleFactDrop reason)
    {
        var read = Read(Article, new ArticleFactClaim(kind, piece));

        Assert.Empty(read.Facts);
        Assert.Equal([new DroppedFacts(reason, 1)], read.Dropped);
    }

    [Fact]
    public void A_sentence_is_kept_once_for_each_kind_pointed_at_in_it()
    {
        var read = Read(Article, new(DeedMethod, "以保證獲利 招攬民眾"), new(DeedMethod, "將款項轉匯至海外帳戶"), new(DeedPlace, "新北市板橋區"), new(DeedDate, "民國112年3月起"), new(DeedPlace, "花蓮"));

        Assert.Equal([new(DeedMethod, Told), new(DeedPlace, Told), new ArticleFact(DeedDate, Told)], read.Facts);
        Assert.Equal(("v", new DroppedFacts(NotInText, 1)), (read.Version, Assert.Single(read.Dropped)));
    }

    [Fact]
    public void A_piece_in_the_other_script_finds_the_sentence_as_the_article_writes_it()
    {
        const string told = "嫌疑人李志明于2025年5月在厦门市思明区以投资虚拟货币为名诱骗被害人";

        Assert.Equal(told, Assert.Single(Read(told + "。", new ArticleFactClaim(DeedPlace, "廈門市思明區")).Facts).Quote);
    }

    [Theory]
    [InlineData("臺中地檢署今天起訴張文華。張文華在臺中的公寓內藏放毒品。", "臺中", "張文華在臺中的公寓內藏放毒品")]
    [InlineData("張文華在高雄市前鎮區行騙。警方在高雄市前鎮區逮捕他。", "高雄市前鎮區", "張文華在高雄市前鎮區行騙")]
    public void The_quote_is_the_first_sentence_that_tells_it_and_for_a_place_not_as_an_agency_s(string text, string place, string quote) =>
        Assert.Equal(quote, Assert.Single(Read(text, new ArticleFactClaim(DeedPlace, place)).Facts).Quote);

    [Fact]
    public void A_piece_over_60_characters_and_a_sentence_over_200_are_dropped()
    {
        var (sixty, sixtyOne) = (new string('甲', 60), new string('乙', 61));
        var read = Read($"{sixty}。{sixtyOne}。丙丁{new string('戊', 199)}。", new(DeedMethod, sixty), new(DeedMethod, sixtyOne), new(DeedMethod, "丙丁"));

        Assert.Equal(sixty, Assert.Single(read.Facts).Quote);
        Assert.Equal([new(PieceTooLong, 1), new DroppedFacts(SentenceTooLong, 1)], read.Dropped);
    }

    [Fact]
    public void No_more_than_six_of_a_kind_are_read()
    {
        var told = Enumerable.Range(1, 8).Select(i => $"張文華在第{i}處行騙").ToList();

        Assert.Equal(told.Take(6), Read(string.Join("。", told), [.. told.Select(t => new ArticleFactClaim(DeedPlace, t[4..7]))]).Facts.Select(f => f.Quote));
    }
}
