using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

internal static class ReportedCase
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    public static CaseRecord Record() => new(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, 1, 1, T0, T0);

    public static AnalysisRecord PairRevision()
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1981, 3, 5), ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["Chang Wen-hua"], [new PartialDate(1970, 3, 5)], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 3));
        return CaseRevisions.First(analysis, ExplanationBuilder.Build(input, analysis));
    }
}
