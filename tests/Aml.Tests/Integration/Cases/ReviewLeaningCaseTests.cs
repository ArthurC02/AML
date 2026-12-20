using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// docs/domain/screening-and-sources.md#leaning-of-a-review through the analysis, the explanation and the report: a leaning
/// REVIEW reads 不符合（待審核）（REVIEW） wherever its result is worded, its code among the reasons. Invented persons: the
/// customer 張文華, a man born 1980-05-20, Taiwanese.
/// </summary>
[Integration(typeof(CaseAnalyzer), typeof(ExplanationBuilder), typeof(CaseReport))]
public class ReviewLeaningCaseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_summary_and_the_report_word_a_leaning_REVIEW_as_not_matching_under_review(bool statedDifference)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        IReadOnlyList<NewsItem> news = [new(new("1"), null, "標題", "某報", new PartialDate(2026, 11, 20), statedDifference ? "張文華（女）涉嫌詐欺。" : "張文華涉嫌詐欺。")];
        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = news }, []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 16));
        var explanation = ExplanationBuilder.Build(input, analysis);
        var hit = Assert.Single(explanation.Hits);
        var t0 = new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
        var hits = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, t0, t0),
            new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.Review, analysis, explanation, null, null, t0), ReportView.Summary).Tables.Single(t => t.Name == "命中");
        var row = Assert.Single(hits.Rows);
        object? Cell(string header) => row[hits.Columns.Select(c => c.Header).ToList().IndexOf(header)];

        Assert.Equal((statedDifference, statedDifference), (analysis.Hits[0].LeansNoMatch, hit.LeansNoMatch));
        Assert.Contains(statedDifference ? "；對外結果：不符合（待審核）（REVIEW），" : "；對外結果：待審核（REVIEW），", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal(statedDifference ? 1 : 0, hit.Summary.Conclusion.Split("傾向不符合（REVIEW_LEANS_NO_MATCH）").Length - 1);
        Assert.Equal((statedDifference ? "不符合（待審核）" : "待審核", "REVIEW"), (Cell("結果"), Cell("結果代碼")));
    }
}
