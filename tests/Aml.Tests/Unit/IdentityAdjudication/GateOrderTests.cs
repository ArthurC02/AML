using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The hard conflict gate's order (identity-adjudication.md#hard-conflict-gate): the validated rules in their order (death
/// before birth, impossible age, the DOB conflict, the stated-value conflict, opposite genders, the national-ID conflict),
/// and the pending impossible role after every validated rule, so a pending rule never hides a validated one (the
/// requester's, not a user ruling). One row for each pair of rules that can hold together (the DOB conflict and the stated-value
/// conflict cannot: the stated one needs a Profile without a DOB), each rule alone too: a swapped order fails a row.
/// Invented customer 張文華, male, born 2004-06-01, TW national ID A123456789.
/// </summary>
[Unit(typeof(HardConflictGate))]
public class GateOrderTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private const string Org = "宏遠投資股份有限公司";

    private const string Death = "death";
    private const string Age = "age";
    private const string Dob = "dob";
    private const string Stated = "stated";
    private const string Sex = "gender";
    private const string Id = "id";
    private const string Role = "role";

    [Theory]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death)]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age)]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, Dob)]
    [InlineData(ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch, Stated)]
    [InlineData(ReasonCodes.GenderConflict, IdentityDecision.NoMatch, Sex)]
    [InlineData(ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, Id)]
    [InlineData(ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review, Role)]
    // Death before birth first.
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Age)]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Dob)]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Stated)]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Sex)]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Id)]
    [InlineData(ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, Death, Role)]
    // Then impossible age.
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age, Dob)]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age, Stated)]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age, Sex)]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age, Id)]
    [InlineData(ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, Age, Role)]
    // Then the DOB conflict.
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, Dob, Sex)]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, Dob, Id)]
    [InlineData(ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, Dob, Role)]
    // Then the stated-value conflict.
    [InlineData(ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch, Stated, Sex)]
    [InlineData(ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch, Stated, Id)]
    [InlineData(ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch, Stated, Role)]
    // Then opposite genders, then the national-ID conflict; the pending impossible role last.
    [InlineData(ReasonCodes.GenderConflict, IdentityDecision.NoMatch, Sex, Id)]
    [InlineData(ReasonCodes.GenderConflict, IdentityDecision.NoMatch, Sex, Role)]
    [InlineData(ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, Id, Role)]
    public void The_first_rule_in_the_gates_order_decides(string code, IdentityDecision decision, params string[] rules)
    {
        var (s, p, news) = Pair(rules);
        var r = IdentityDecisionPolicy.Decide(s, p, news, AsOf);
        Assert.Equal((code, decision), (r.HardConflict, r.Decision));
        Assert.Equal([code], r.ReasonCodes);
    }

    private static (ScreenedSubject S, SourceProfile P, IReadOnlyList<NewsItem> News) Pair(string[] rules)
    {
        bool On(string rule) => rules.Contains(rule);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Core.SharedKernel.Gender.Male, new PartialDate(2004, 6, 1), ["TW"],
            On(Id) ? new Document("TW_NATIONAL_ID", "A123456789") : null, null, null, null, [], []);
        List<ProfileRole> roles = [];
        // 10 years old at a dated role: under 14.
        if (On(Age)) roles.Add(new ProfileRole("經理", Org, new PartialDate(2015, 1, 1)));
        // 18 years old on 2022-12-31, when adulthood was 20.
        if (On(Role)) roles.Add(new ProfileRole("董事", Org, new PartialDate(2022, 12, 31)));
        var female = On(Sex);
        // The national ID three positions from the customer's, valid, its gender digit the Profile's own; the death more than
        // two years before the customer's birth.
        IReadOnlyList<Document>? documents = On(Id) ? [new Document("TW_NATIONAL_ID", female ? "A223456772" : "A124556788")] : null;
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), female ? Core.SharedKernel.Gender.Female : Core.SharedKernel.Gender.Male, ["張文華"],
            On(Dob) ? [new PartialDate(1950, 1, 1)] : [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], roles, [], null, [], [],
            Documents: documents, DateOfDeath: On(Death) ? new PartialDate(2001, 1, 1) : null);
        // 60 at the report date 2020-01-01, where the customer was 15.
        IReadOnlyList<NewsItem> news = On(Stated) ? [new NewsItem(new("1"), "DOC1", "標題", "某報", new PartialDate(2020, 1, 1), "張文華（60歲）涉嫌詐欺。")] : [];
        return (s, p, news);
    }
}
