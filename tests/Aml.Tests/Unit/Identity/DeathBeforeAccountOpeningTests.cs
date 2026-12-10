using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// A Profile person who died before the customer opened the account (identity-adjudication.md#death-before-account-opening):
/// the recorded conflict DEATH_BEFORE_ACCOUNT_OPENING, rows 3 and 4 ruled out, REVIEW, never NO_MATCH. Invented values: the
/// customer 張文華 / Chang Wen-hua, born 1980-05-20, opened the account on 2015-03-02.
/// </summary>
public class DeathBeforeAccountOpeningTests
{
    private static readonly PartialDate Opened = new(2015, 3, 2);

    private static ScreenedSubject Customer(PartialDate? opened) =>
        new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []) { AccountOpenedOn = opened };

    private static SourceProfile Profile(PartialDate? death, params PartialDate[] dobs) =>
        new("DJ:1", Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], DateOfDeath: death);

    private static bool Signals(IdentityResult r) => r.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening);

    [Theory]
    [InlineData("2010-06-01", "2015-03-02", "", true)]   // a full date of death before the opening day
    [InlineData("2015-03-01", "2015-03-02", "", true)]   // the day before the opening day
    [InlineData("2015-03-02", "2015-03-02", "", false)]  // the same day: not before
    [InlineData("2010", "2015-03-02", "", true)]         // every day of 2010 precedes the opening
    [InlineData("2015", "2015-03-02", "", false)]        // the same year: some day of 2015 is after the opening
    [InlineData("2010-06-01", null, "", false)]          // no account-opening date
    [InlineData(null, "2015-03-02", "", false)]          // no date of death
    [InlineData("2010-06-01", "2015-03-02", "related", false)]
    [InlineData("2010-06-01", "2015-03-02", "entity", false)]
    [InlineData("2010-06-01", "2015-03-02", "high", false)] // a full DOB that agrees (HIGH) outranks it
    public void A_death_before_the_account_opening_is_recorded_and_never_concludes(string? death, string? opened, string variant, bool signals)
    {
        var s = Customer(PartialDate.Parse(opened));
        if (variant == "related") s = s with { Role = SubjectRole.RelatedParty, Relationship = "配偶" };
        var p = Profile(PartialDate.Parse(death));
        if (variant == "entity") p = p with { RecordType = "Entity" };
        if (variant == "high") p = p with { DatesOfBirth = [new PartialDate(1980, 5, 20)] };
        var r = IdentityDecisionPolicy.Decide(s, p, []);
        Assert.Equal((signals, (string?)null), (Signals(r), r.HardConflict));
        if (signals) Assert.Equal(IdentityDecision.Review, r.Decision);
    }

    [Fact]
    public void A_death_before_the_customers_birth_stands_alone_and_concludes()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(Opened), Profile(new PartialDate(1970, 1, 2)), []);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.DeathBeforeCustomerBirth), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.DeathBeforeCustomerBirth], r.ReasonCodes);
    }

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
        var input = new CaseInput(s, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);
        Assert.StartsWith("名單記載死亡日期 2010-06-01，早於客戶開戶日期 2015-03-02；已故者不能開戶，可能是另一人，未自動判定，請覆核（DEATH_BEFORE_ACCOUNT_OPENING）。相符：",
            h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("衝突：名單死亡日期與開戶日期；", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }
}
