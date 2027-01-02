using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Tests.Performance.Cases;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(SourceConditions))]
public class ScreeningPolicyWallClockTests
{
    private static readonly SourceProfile AdverseMedia = PairInputs.Listed() with { Categories = [new SourceCategory("Adverse Media", null)] };

    [Fact]
    public void A_clause_of_many_keywords_is_read_in_linear_time() => ThreadWork.Within(TimeSpan.FromSeconds(3), () =>
    {
        var news = "張文華" + string.Concat(Enumerable.Repeat("起訴", 200_000));
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(AdverseMedia, news, TestDates.AsOf)).LegalStage);
    });

    [Theory]
    [InlineData("subject")]
    [InlineData("defendant line")]
    public void A_ruling_with_hostile_runs_is_read_in_linear_time(string shape)
    {
        var news = shape == "subject"
            ? "主文\n" + new string('與', 80) + "#張文華處有期徒刑一年。"
            : string.Concat(Enumerable.Repeat("上訴人即", 80)) + "張文華\n主文\n張文華處有期徒刑一年。";
        ThreadWork.Within(TimeSpan.FromSeconds(2), () => Assert.Single(SourceConditions.Determine(AdverseMedia, news, TestDates.AsOf)));
    }

    [Fact]
    public void Unclosed_quotes_are_read_in_linear_time() => ThreadWork.Within(TimeSpan.FromSeconds(3), () =>
    {
        var news = "張文華遭起訴" + new string('「', 1_000_000);
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(AdverseMedia, news, TestDates.AsOf)).LegalStage);
    });
}
