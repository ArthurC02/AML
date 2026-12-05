using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Tests.Unit.Screening;

[Collection("Wall-clock bounded tests")]
public class ScreeningPolicyWallClockTests
{
    private static SourceProfile Profile(string category, string? sub = null) =>
        new("DJ:1", Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory(category, sub)], [], [], [], null, [], []);

    [Fact]
    public void a_clause_of_many_keywords_is_read_in_linear_time()
    {
        // The modal was looked for again before every keyword: 200,000 起訴 in one clause took 13 s.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var news = "張文華" + string.Concat(Enumerable.Repeat("起訴", 200_000));
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news)).LegalStage);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3), $"took {started.Elapsed}");
    }

    // 及 and 與 are ideographs, so a backtracking order subject split a run of them in every way: 80 took minutes. And
    // 上訴人即 is also 上訴人 + 即, so a long run of it before no 被告 was tried in every split.
    [Theory]
    [InlineData("subject")]
    [InlineData("defendant line")]
    public void a_ruling_with_hostile_runs_is_read_in_linear_time(string shape)
    {
        var news = shape == "subject"
            ? "主文\n" + new string('與', 80) + "#張文華處有期徒刑一年。"
            : string.Concat(Enumerable.Repeat("上訴人即", 80)) + "張文華\n主文\n張文華處有期徒刑一年。";
        var started = System.Diagnostics.Stopwatch.StartNew();
        Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), $"{shape} took {started.Elapsed}");
    }

    [Fact]
    public void unclosed_quotes_are_read_in_linear_time()
    {
        // A backtracking quote pattern rescanned to the end from every unclosed 「.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var news = "張文華遭起訴" + new string('「', 1_000_000);
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news)).LegalStage);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3), $"took {started.Elapsed}");
    }
}
