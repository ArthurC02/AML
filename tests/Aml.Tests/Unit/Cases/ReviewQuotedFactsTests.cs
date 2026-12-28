using Aml.Core.Cases.Report;
using Aml.Core.PublicTextReading.Digest;
using static Aml.Core.PublicTextReading.Digest.ArticleFactKind;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class ReviewQuotedFactsTests
{
    private const string Indicted = "臺北地檢署今天依詐欺罪起訴張文華";
    private const string Told = "檢方指出，張文華自民國112年3月起，在新北市板橋區設立晨曦甲乙投資顧問公司，以保證每月獲利百分之五為由招攬民眾，再將收得的款項轉匯至海外帳戶";

    private static Dictionary<string, string?> Answered(string text, IReadOnlyList<ArticleFactClaim>? claims) => Answers(Report(Input([], Article(text)), claims: claims), "B｜");

    private static string PointedAt(string question) => $"\n語言模型指出可能寫到{question}的報導原句（請自行判讀，未認定是誰的行為）：「{Told}」。";

    [Fact]
    public void The_sentences_the_model_pointed_at_stand_beside_the_rules_answers_as_sentences_to_be_read()
    {
        var text = $"{Indicted}。{Told}。";
        var (without, answers) = (Answered(text, null), Answered(text, [new(DeedMethod, "以保證每月獲利百分之五為由招攬民眾"), new(DeedMethod, "將收得的款項轉匯至海外帳戶"),
            new(DeedPlace, "新北市板橋區"), new(DeedDate, "民國112年3月起")]));

        Assert.Equal($"名單人物張文華：詐欺（風險類別：詐欺）。\n報導原句：「{Indicted}」。" + PointedAt("行為手法"), answers["P14"]);
        Assert.Equal("報導所載承辦或裁判機關：臺北地檢署（機關所在，不是當事人地址）。\n行為發生地：未讀出，請看原文。" + PointedAt("行為發生地"), answers["P15"]);
        Assert.Equal("名單人物張文華：起訴 2026-05-20（原文「今天」）。\n以上是偵查、起訴、判決等程序的日期；行為發生日期未讀出。" + PointedAt("行為發生日期"), answers["P16"]);
        Assert.All(["P14", "P15", "P16"], number => Assert.StartsWith(without[number]!, answers[number], StringComparison.Ordinal));
        Assert.Equal(without["P13"], answers["P13"]);
    }

    [Fact]
    public void A_sentence_the_rules_quoted_is_not_told_twice_and_a_model_that_found_nothing_adds_nothing()
    {
        const string text = "檢方依詐欺罪起訴以假投資行騙的張文華。";

        Assert.Equal(Answered(text, null), Answered(text, [new(DeedMethod, "以假投資行騙")]));
        Assert.Equal(Answered(text, null), Answered(text, []));
    }
}
