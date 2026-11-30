using Aml.Core.Cases;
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

    [Fact]
    public void unclosed_quotes_are_read_in_linear_time()
    {
        // A backtracking quote pattern rescanned to the end from every unclosed 「.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var news = "張文華遭起訴" + new string('「', 1_000_000);
        Assert.Equal(LegalStage.Indicted, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news)).LegalStage);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(3.25), $"took {started.Elapsed}");
    }
}
