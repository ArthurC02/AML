using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The calendar-year pattern (identity-adjudication.md#birth-date-tolerance) in the summary and the score: its note leads the
/// summary and the score is capped at REVIEW. The pattern itself: Unit/IdentityAdjudication/IdentityEvidenceTests.
/// </summary>
[Unit(typeof(ScoringRule), typeof(Aml.Core.Cases.Explanation.ExplanationBuilder), typeof(CaseAnalyzer))]
public class CalendarPatternCaseTests
{
    private static ScreenedSubject Subject(PartialDate? dob = null, Gender gender = Gender.Male) =>
        new(SubjectRole.Customer, null, ["張文華"], gender, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    [Fact]
    public void The_calendar_pattern_is_a_reason_code_and_its_note_leads_the_summary()
    {
        var s = Subject(new PartialDate(1981, 3, 5));
        var p = Profile(new PartialDate(1970, 3, 5));
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((IdentityDecision.Review, (int?)6), (r.Decision, r.Stage3Row));
        Assert.Equal([ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.DobCalendarYearPattern], r.ReasonCodes);

        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(Aml.Core.Cases.Explanation.ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 3))).Hits);
        Assert.StartsWith("客戶 1981-03-05、名單 1970-03-05，出生年恰相差 11 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核（DOB_CALENDAR_YEAR_PATTERN）。相符：",
            h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }

    [Fact]
    public void The_calendar_pattern_caps_the_score_at_review()
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var s = Subject(new PartialDate(1981, 3, 5)) with
        {
            Document = doc,
            ReferenceNumber = "REF-1",
            Employments = [new Employment("宏遠投資股份有限公司", null, new PartialDate(2020), new PartialDate(2024))],
        };
        var p = Profile(new PartialDate(1970, 3, 5)) with
        {
            Documents = [doc],
            OtherIdentifiers = [new OtherIdentifier("Reference", "REF-1")],
            Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(2020), new PartialDate(2024))],
        };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier), (r.Decision, r.Stage3Row));
        var score = ScoringRule.Identity(r, entityRecord: false);
        Assert.Equal(60m, score.Total);
        Assert.Equal([ScoringRule.CappedDobCalendarYearPattern], score.Applied);
    }
}
