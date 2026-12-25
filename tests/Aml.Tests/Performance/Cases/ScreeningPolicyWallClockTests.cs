using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Tests.Performance.Cases;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(SourceConditions))]
public class ScreeningPolicyWallClockTests
{
    private static SourceProfile Profile(string category, string? sub = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory(category, sub)], [], [], [], null, [], []);

    [Fact]
    public void a_clause_of_many_keywords_is_read_in_linear_time()
    {
        var started = ThreadTime.Now;
        var news = "張文華" + string.Concat(Enumerable.Repeat("起訴", 200_000));
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf)).LegalStage);
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(3), $"took {took} of processor time");
    }

    [Theory]
    [InlineData("subject")]
    [InlineData("defendant line")]
    public void a_ruling_with_hostile_runs_is_read_in_linear_time(string shape)
    {
        var news = shape == "subject"
            ? "主文\n" + new string('與', 80) + "#張文華處有期徒刑一年。"
            : string.Concat(Enumerable.Repeat("上訴人即", 80)) + "張文華\n主文\n張文華處有期徒刑一年。";
        var started = ThreadTime.Now;
        Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(2), $"{shape} took {took} of processor time");
    }

    [Fact]
    public void unclosed_quotes_are_read_in_linear_time()
    {
        var started = ThreadTime.Now;
        var news = "張文華遭起訴" + new string('「', 1_000_000);
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf)).LegalStage);
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(3), $"took {took} of processor time");
    }
}
