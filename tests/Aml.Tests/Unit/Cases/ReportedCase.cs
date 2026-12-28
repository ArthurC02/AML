using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

internal static class ReportedCase
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    public static CaseInput EmptyInput { get; } = new(new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, [], null, null, null, null, [], []), [],
        new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);

    public static CaseRecord Record(CaseStatus status = CaseStatus.Open, int revision = 1) =>
        new(new CaseId("c1"), "s1", new TriggerEventId("e1"), status, revision, 1, T0, T0);

    public static IReadOnlyList<ReportTable> Tables(AnalysisRecord revision, ReportView view = ReportView.Summary) => CaseReport.Of(Record(), revision, view).Tables;

    public static Dictionary<string, object?> About(AnalysisRecord revision) =>
        CaseReport.Of(Record(CaseStatus.InReview), revision, ReportView.Summary).Tables[0].Rows.Where(r => (string?)r[0] == "案件").ToDictionary(r => (string)r[1]!, r => r[2]);

    public static AnalysisRecord PairRevision(PartialDate? profileBorn = null, string? newsText = null)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1981, 3, 5), ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["Chang Wen-hua"], [profileBorn ?? new PartialDate(1970, 3, 5)], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var news = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>();
        if (newsText is not null) news[new("1")] = [new NewsItem(new("1"), null, "詐欺案起訴", "news.example.test", new PartialDate(2026, 11, 1), newsText)];
        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, news, []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 3));
        return new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.Review, analysis, ExplanationBuilder.Build(input, analysis), null, null, T0);
    }
}
