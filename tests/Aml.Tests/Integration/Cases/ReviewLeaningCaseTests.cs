using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// docs/domain/screening-and-sources.md#leaning-of-a-review through the analysis, the explanation and the report: a leaning
/// REVIEW reads 不符合（待審核）（REVIEW） or 符合（待審核）（REVIEW） wherever its result is worded, its code among the reasons. Invented persons: the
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

        var leaning = statedDifference ? Leaning.TowardNoMatch : Leaning.None;
        Assert.Equal((leaning, leaning), (analysis.Hits[0].Leaning, hit.Leaning));
        Assert.Contains(statedDifference ? "；對外結果：不符合（待審核）（REVIEW），" : "；對外結果：待審核（REVIEW），", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal(statedDifference ? 1 : 0, hit.Summary.Conclusion.Split("傾向不符合（REVIEW_LEANS_NO_MATCH）").Length - 1);
        Assert.Equal((statedDifference ? "不符合（待審核）" : "待審核", "REVIEW"), (Cell("結果"), Cell("結果代碼")));
    }

    // An invented company, its tax number equal to a Sanction record's valid number registered in Taiwan. Labelled a uniform
    // number on the record it concludes (HIT), whatever its nationality cell or address (user, 2026-12-21); labelled generically
    // it is PROBABLE_MATCH, a REVIEW leaning toward MATCH (user, 2026-12-21: 「…則為REVIEW(MATCH)」).
    [Theory]
    [InlineData("AMBIGUOUS:國籍 1", true, "統一編號", "符合", "HIT", 0)]
    [InlineData("PLACEHOLDER_TEXT:國籍 1", true, "統一編號", "符合", "HIT", 0)]
    [InlineData("AMBIGUOUS:國籍 1", false, "統一編號", "符合", "HIT", 0)]
    [InlineData(null, false, "統一編號", "符合", "HIT", 0)]
    [InlineData(null, false, "公司登記", "符合（待審核）", "REVIEW", 1)]
    [InlineData("AMBIGUOUS:國籍 1", false, "公司登記", "符合（待審核）", "REVIEW", 1)]
    public void The_summary_and_the_report_word_a_REVIEW_leaning_toward_MATCH(string? finding, bool address, string recordLabel, string label, string code, int leans)
    {
        Address[] addresses = address ? [new("永久地址", "臺北市中山區光明路220號", "臺北市中山區光明路220號", "TW")] : [];
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["鼎盛資產管理股份有限公司"], null, null, finding is null ? ["TW"] : [], null, null,
            new FieldValue("53917462", ValueState.Present), null, addresses, finding is null ? [] : [finding], PartyType: "法人");
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["鼎盛資產管理股份有限公司"], [], ["TW"], [], [new SourceCategory("Sanctions Lists", null)], [], [], [], null, [], [],
            [new Document("REGISTRATION_NUMBER", "53917462", "TW") { TypeAsWritten = recordLabel }], RecordType: "Entity")
        { OfficialList = new("OFAC", "SDN List", "Active", null) };
        var input = new CaseInput(s, [new CandidateRow("鼎盛資產管理股份有限公司", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 21));
        var explanation = ExplanationBuilder.Build(input, analysis);
        var hit = Assert.Single(explanation.Hits);
        var t0 = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
        var hits = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, t0, t0),
            new AnalysisRecord(new CaseId("c1"), 1, hit.PairResult, analysis, explanation, null, null, t0), ReportView.Summary).Tables.Single(t => t.Name == "命中");
        var row = Assert.Single(hits.Rows);
        object? Cell(string header) => row[hits.Columns.Select(c => c.Header).ToList().IndexOf(header)];

        Assert.Equal(leans == 1 ? Leaning.TowardMatch : Leaning.None, hit.Leaning);
        Assert.Contains($"對外結果：{label}（{code}）", hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal(leans, hit.Summary.Conclusion.Split("傾向符合（REVIEW_LEANS_MATCH）").Length - 1);
        Assert.Equal(leans == 1 ? IdentityDecision.ProbableMatch : IdentityDecision.Match, analysis.Hits[0].Identity.Decision);
        Assert.Equal((label, code), (Cell("結果"), Cell("結果代碼")));
    }
}
