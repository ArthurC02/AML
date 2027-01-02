using Aml.Core.Cases.Report;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseReport))]
public class ReviewGoldenTests
{
    [Theory]
    [MemberData(nameof(GoldenCaseFiles.Cases), MemberType = typeof(GoldenCaseFiles))]
    public void Every_news_and_source_question_of_a_golden_case_is_answered(string gc)
    {
        var (record, revision) = GoldenCaseFiles.Stored(gc);

        var report = CaseReport.Of(record, revision);

        var blocks = report.Candidates.SelectMany(c => c.Blocks).ToList();
        Assert.Equal(revision.Explanation.Alerts.Sum(a => a.NewsDigests.Count), blocks.Count(b => b.ScoreGroup == "1B" && b.Answers.Count == 7));
        Assert.Equal(revision.Explanation.Alerts.Sum(a => a.Sources.Count), blocks.Count(b => b.ScoreGroup == "1C" && b.Answers.Count == 6));
        Assert.All(blocks.Where(b => b.ScoreGroup is "1B" or "1C").SelectMany(b => b.Answers), a => Assert.False(string.IsNullOrWhiteSpace(a.Answer)));
    }
}
