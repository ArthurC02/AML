using Aml.Core.Cases.Report;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class OverturnedSentenceTests
{
    private const string Since = "報導載明其後改判無罪";

    [Theory]
    [InlineData("張文華被判刑三年，併科罰金五萬元，二審撤銷原判，改判張文華無罪。")]
    [InlineData("張文華被判刑三年，併科罰金五萬元，二審撤銷原判，宣告原審被告人張文華無罪。")]
    [InlineData("张文华一审被判刑三年，并科罚金五万元。法院撤销原审判决，宣告原审被告人张文华无罪。")]
    [InlineData("张文华被判刑三年，并科罚金五万元，二审撤销原判，改判张文华无罪。")]
    [InlineData("張文華一審遭判刑三年，併科罰金五萬元。二審改判張文華無罪。")]
    [InlineData("高院改判張文華無罪。張文華一審遭判刑三年，併科罰金五萬元。")]
    [InlineData("張文華一審遭判刑三年，併科罰金五萬元。高院撤銷原判決，改諭知張文華無罪。")]
    public void A_sentence_the_report_says_was_overturned_says_so_beside_its_penalty_and_fine(string text)
    {
        var answers = Answers(Report(Article(text)), "B｜");

        Assert.Equal(2, Count(answers["P12"]!.Split('\n')[0]));
        Assert.Equal(2, Count(answers["P13"]!));
        Assert.Contains("判決無罪", answers["P12"], StringComparison.Ordinal);
        Assert.Contains("判決無罪", answers["P13"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("張文華被判刑三年，另案李志強改判無罪。")]
    [InlineData("張文華被判刑三年，李志強二審改判無罪。")]
    [InlineData("張文華被判刑三年，請求撤銷原判。")]
    [InlineData("張文華被判刑三年，上訴請求改判無罪。")]
    [InlineData("張文華被判刑三年，二審未改判無罪。")]
    [InlineData("張文華被判刑三年，二審就洗錢部分改判無罪。")]
    [InlineData("張文華被判刑三年，另案二審改判張文華無罪。")]
    [InlineData("張文華一審無罪，二審改判張文華有期徒刑三年。")]
    [InlineData("張文華二審改判無罪。最高法院發回，更一審判處張文華有期徒刑三年。")]
    [InlineData("張文華因詐欺、偽造文書被判刑三年。二審就詐欺罪改判張文華無罪，偽造文書罪仍維持。")]
    [InlineData("張文華因詐欺、偽造文書被判刑三年。二審詐欺罪改判張文華無罪。")]
    [InlineData("張文華因偽造文書被判刑二年。張文華因詐欺被判刑三年，二審改判張文華無罪。")]
    [InlineData("張文華2015年曾被判刑。張文華一審被判刑三年，二審改判張文華無罪。")]
    [InlineData("二審改判張文華無罪。地院另判處張文華竊盜罪有期徒刑二年。")]
    [InlineData("二審改判張文華無罪。地院重新判處張文華有期徒刑二年。")]
    [InlineData("張文華一審被判刑三年，最高法院撤銷二審改判張文華無罪的判決。")]
    [InlineData("張文華被判刑三年，張文華請求法院諭知無罪。")]
    [InlineData("張文華被判刑三年，辯護人請求撤銷原判，宣告張文華無罪。")]
    [InlineData("張文華被判刑三年，二審撤銷原判，宣告原審被告人李志強無罪。")]
    [InlineData("張文華被判刑三年，辯護人請求撤銷原判，改判張文華無罪。")]
    [InlineData("張文華被判刑三年，二審撤銷原判，宣告共同被告李志強無罪。")]
    [InlineData("張文華被判刑三年，乙案二審撤銷原判，改判無罪。")]
    [InlineData("張文華被判刑三年，辯護人聲請撤銷原判，改判張文華無罪。")]
    [InlineData("張文華被判刑三年，上訴請撤銷原判，改判無罪。")]
    [InlineData("張文華被判刑三年，家屬希望撤銷原判，改判無罪。")]
    [InlineData("更一審判處張文華有期徒刑三年。二審改判張文華無罪。")]
    [InlineData("張文華被判刑三年定讞。二審改判張文華無罪。")]
    [InlineData("張文華被判刑三年。張文華涉詐欺案，二審撤銷原判，改判張文華無罪。")]
    [InlineData("張文華2020年因傷害罪被判刑二年。張文華因案遭起訴，二審改判張文華無罪。")]
    [InlineData("張文華被判刑三年，法院未諭知張文華無罪。")]
    [InlineData("張文華二審改判有罪。張文華一審獲判無罪，二審改判有期徒刑三年。")]
    public void Nothing_less_overturns_a_sentence(string text) =>
        Assert.DoesNotContain(Since, string.Concat(Answers(Report(Article(text)), "B｜").Values), StringComparison.Ordinal);

    [Fact]
    public void A_sentence_passed_again_after_the_acquittal_stands_beside_the_one_overturned()
    {
        var gist = Answers(Report(Article("張文華一審遭判刑三年。高院改判張文華無罪。最高法院發回，張文華遭判刑。")), "B｜")["P12"]!.Split('\n')[0];

        Assert.Contains($"判決有罪（三年；{Since}）", gist, StringComparison.Ordinal);
        Assert.EndsWith("高院判決無罪；最高法院判決有罪[S1]。", gist, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("張文華被判刑三年，李志強二審改判無罪。", "判決無罪")]
    [InlineData("張文華遭起訴，他獲不起訴處分。", "不起訴")]
    public void What_clears_a_person_who_is_open_is_told_beside_the_person_s_own_steps(string text, string told)
    {
        var answers = Answers(Report(Article(text)), "B｜");

        Assert.Contains($"對象待核，請看原文：{told}", answers["P12"], StringComparison.Ordinal);
        Assert.Contains($"對象待核，請看原文：{told}", answers["P13"], StringComparison.Ordinal);
    }

    private static int Count(string told) => told.Split(Since).Length - 1;
}
