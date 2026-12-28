using Aml.Core.PublicTextReading.Digest;
using static Aml.Core.PublicTextReading.Digest.ArticleFactKind;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ArticleFacts))]
public class ArticleFactsTrialTests
{
    private const string Nonsense = "每本支付800im_error_error_error_error_error_error_error_error_error_error_error_error0";

    private static IEnumerable<ArticleFactClaim> Pieces(ArticleFactKind kind, string answer) =>
        answer.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(piece => new ArticleFactClaim(kind, piece));

    [Theory]
    [InlineData("臺北地檢署今天依詐欺罪起訴張文華。檢方指出，張文華自民國112年3月起，在新北市板橋區設立晨曦甲乙投資顧問公司，以保證每月獲利百分之五為由招攬民眾，再將收得的款項轉匯至海外帳戶。",
        "以保證每月獲利百分之五為由招攬民眾|將收得的款項轉匯至海外帳戶", "新北市板橋區", "民國112年3月起", "")]
    [InlineData("臺中地檢署今天依銀行法起訴張文華與另一名男子李志明，兩人以宏丙貿易公司名義辦理匯兌，不法所得約新臺幣2000萬元。", "以宏丙貿易公司名義辦理匯兌", "臺中", "", "臺中")]
    [InlineData("高雄市警方逮捕李志明。警方調查，李志明去年8月間假冒南丁電子公司的財務主管，發送電子郵件要求客戶將貨款改匯至他控制的帳戶，被害公司損失約300萬元。",
        "假冒南丁電子公司的財務主管|發送電子郵件要求客戶將貨款改匯至他控制的帳戶", "", "去年8月間", "")]
    [InlineData("調查局查出，林美玲於2024年1月至6月間，在桃園市中壢區的住處收購人頭帳戶，每本支付8000元，再轉售給詐騙集團使用。",
        "收購人頭帳戶|" + Nonsense + "|再轉售給詐騙集團使用", "桃園市中壢區的住處", "2024年1月至6月間", Nonsense)]
    [InlineData("金管會指出，己庚生技公司前董事長張文華在重大利空消息公開前，於2023年11月14日出脫持股500張，規避損失約1200萬元。", "出脫持股500張", "", "2023年11月14日", "")]
    [InlineData("檢方認定，張文華利用辛壬建設、癸子實業與丑寅國際三家公司互開不實發票，虛增營業額，向銀行詐貸1億元。李志明則是銀行經理，未被起訴。",
        "利用辛壬建設、癸子實業與丑寅國際三家公司互開不實發票，虛增營業額，向銀行詐貸1億元", "", "", "")]
    [InlineData("張文華十年前曾因賭博罪被判刑。這次警方查獲他在基隆市一處倉庫內藏放走私香菸，並循線查出貨櫃於今年4月由基隆港進口。", "走私香菸", "基隆市一處倉庫內", "今年4月", "")]
    [InlineData("警方通报，嫌疑人李志明于2025年5月在厦门市思明区以投资虚拟货币为名，诱骗多名被害人向卯辰科技公司账户转账。",
        "以投资虚拟货币为名，诱骗多名被害人向卯辰科技公司账户转账", "厦门市思明区", "2025年5月", "")]
    [InlineData("海巡署在屏東外海攔查漁船「福巳號」，查獲船長王大同走私毒品，並將他移送屏東地檢署偵辦。據查，毒品藏在船艙夾層。", "走私毒品", "屏東外海", "", "")]
    public void Of_the_real_answers_to_the_invented_articles_only_the_agency_s_city_and_the_nonsense_go(string text, string methods, string places, string dates, string dropped)
    {
        List<ArticleFactClaim> claims = [.. Pieces(DeedMethod, methods), .. Pieces(DeedPlace, places), .. Pieces(DeedDate, dates)];

        Assert.All(claims, claim =>
        {
            var quote = ArticleFacts.Read(new(text), [claim], "trial").Facts.SingleOrDefault()?.Quote;
            Assert.Equal(claim.Piece != dropped, quote is not null && text.Contains(quote, StringComparison.Ordinal) && quote.Contains(claim.Piece, StringComparison.Ordinal));
        });
    }
}
