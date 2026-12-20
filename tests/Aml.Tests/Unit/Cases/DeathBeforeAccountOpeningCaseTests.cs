using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A Profile person who died before the customer opened the account (identity-adjudication.md#death-before-account-opening),
/// in the score and the explanation. The identity rule: Unit/IdentityAdjudication/DeathBeforeAccountOpeningTests.
/// </summary>
[Unit(typeof(ScoringRule), typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class DeathBeforeAccountOpeningCaseTests
{
    private static readonly PartialDate Opened = new(2015, 3, 2);

    private static ScreenedSubject Customer(PartialDate? opened) =>
        new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []) { AccountOpenedOn = opened };

    private static SourceProfile Profile(PartialDate? death, params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], DateOfDeath: death);

    [Fact]
    public void It_rules_out_row_four_and_is_noted_beside_the_points()
    {
        // A Profile DOB agreeing to the month (MEDIUM): row 4 without the code, row 5 with it.
        var p = Profile(new PartialDate(2010, 6, 1), new PartialDate(1980, 5));
        var without = IdentityDecisionPolicy.Decide(Customer(null), p, []);
        Assert.Equal((IdentityDecision.ProbableMatch, Stage3Rows.ConsistentAtPrecision), (without.Decision, without.Stage3Row));
        Assert.Empty(ScoringRule.Identity(without, entityRecord: false).Applied);

        var with = IdentityDecisionPolicy.Decide(Customer(Opened), p, []);
        Assert.Equal((IdentityDecision.Review, Stage3Rows.PartialSupport), (with.Decision, with.Stage3Row));
        Assert.Equal([ReasonCodes.PartialSupportOnly, ReasonCodes.DeathBeforeAccountOpening, ReasonCodes.NoBilateralDirectIdentifier], with.ReasonCodes);
        var score = ScoringRule.Identity(with, entityRecord: false);
        Assert.Equal([ScoringRule.CappedDeathBeforeAccountOpening], score.Applied);
        Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.DeathBeforeAccountOpening);
    }

    [Fact]
    public void The_explanation_states_both_dates()
    {
        var s = Customer(Opened);
        var p = Profile(new PartialDate(2010, 6, 1));
        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.StartsWith("名單記載死亡日期 2010-06-01，早於客戶開戶日期 2015-03-02；已故者不能開戶，可能是另一人，未自動判定，請覆核（DEATH_BEFORE_ACCOUNT_OPENING）。相符：",
            h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("不一致：名單死亡日期與開戶日期；", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }
}
