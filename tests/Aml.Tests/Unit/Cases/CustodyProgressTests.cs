using Aml.Core.Cases.Report;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class CustodyProgressTests
{
    private static string Gist(string text) => Answers(Report(Input([], Article(text))), "B｜")["P12"]!;

    [Fact]
    public void Each_step_of_the_person_s_custody_is_told_in_turn_and_none_is_left_to_be_checked()
    {
        var gist = Gist("檢方向法院聲請羈押張文華，法院裁定羈押禁見。");

        Assert.StartsWith("名單人物張文華：聲請羈押（僅聲請，非裁定）；羈押（報導載明准許，非執行）", gist, StringComparison.Ordinal);
        Assert.DoesNotContain("對象待核", gist, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("張文華於3月1日被刑事拘留，4月5日被執行逮捕。")]
    [InlineData("张文华于3月1日被刑事拘留，4月5日被执行逮捕。")]
    public void An_arrest_carried_out_after_a_detention_is_told_with_its_own_date(string news) =>
        Assert.Contains("：2026-03-01 逮捕或拘提（是否已執行，請核對原文）；2026-04-05 逮捕或拘提（報導載明已執行）", Gist(news), StringComparison.Ordinal);

    [Fact]
    public void A_ruling_set_aside_is_not_told_as_standing() =>
        Assert.Contains("羈押（報導載明准許，非執行）（報導載明其後原裁定遭撤銷，請核對是否另有裁定）", Gist("法院裁定張文華羈押，檢方抗告後，高院撤銷原裁定發回更裁。"), StringComparison.Ordinal);
}
