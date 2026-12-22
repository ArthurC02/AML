using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.IdentityAdjudication;

// docs/domain/identity-rules.md#hard-conflict-gate
[Integration(typeof(HardConflictGate))]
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

    // The doc's order, the pending impossible role last so it never hides a validated rule (identity-rules.md#hard-conflict-gate).
    private static readonly (string Rule, string Code, IdentityDecision Decision, bool NeedsCustomerDob)[] Order =
    [
        (Death, ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.NoMatch, true),
        (Age, ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch, true),
        (Dob, ReasonCodes.FullDobConflict, IdentityDecision.NoMatch, true),
        (Stated, ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch, true),
        (Sex, ReasonCodes.GenderConflict, IdentityDecision.NoMatch, false),
        (Id, ReasonCodes.NationalIdConflict, IdentityDecision.NoMatch, false),
        (Role, ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review, true),
    ];

    private static readonly bool[] Both = [true, false];

    [Fact]
    public void The_first_rule_in_the_gates_order_that_fires_decides()
    {
        var subsets = Enumerable.Range(0, 1 << Order.Length)
            .Select(mask => Order.Where((_, i) => ((mask >> i) & 1) == 1).Select(o => o.Rule).ToArray())
            .Where(StatedConflictHasAProfileWithoutDob).ToList();
        var space = (from rules in subsets from customerDob in Both select (Rules: rules, CustomerDob: customerDob)).ToList();
        var violation = space.Select(c => (c.Rules, c.CustomerDob, Result: Decide(c.Rules, c.CustomerDob)))
            .Select(x => (x.Rules, x.CustomerDob, x.Result, Expected: Expected(x.Rules, x.CustomerDob)))
            .FirstOrDefault(x => !Holds(x.Result, x.Expected));
        Assert.True(violation.Rules is null,
            $"rules set [{string.Join(", ", violation.Rules ?? [])}], customer {(violation.CustomerDob ? "born 2004-06-01" : "without a date of birth")}: "
            + $"got {violation.Result?.HardConflict ?? "no hard conflict"} {violation.Result?.Decision} [{string.Join(",", violation.Result?.ReasonCodes ?? [])}], "
            + $"expected {(violation.Expected is { } e ? $"{e.Code} {e.Decision}" : "no hard conflict")}");
        Assert.Equal(192, space.Count);
    }

    private static bool StatedConflictHasAProfileWithoutDob(string[] rules) => !(rules.Contains(Dob) && rules.Contains(Stated));

    private static (string Code, IdentityDecision Decision)? Expected(string[] rules, bool customerDob) =>
        Order.Where(o => rules.Contains(o.Rule) && (customerDob || !o.NeedsCustomerDob)).Select(o => ((string, IdentityDecision)?)(o.Code, o.Decision)).FirstOrDefault();

    private static bool Holds(IdentityResult r, (string Code, IdentityDecision Decision)? expected) => expected is { } e
        ? (r.HardConflict, r.Decision) == (e.Code, e.Decision) && r.ReasonCodes.SequenceEqual([e.Code])
        : r.HardConflict is null;

    private static IdentityResult Decide(string[] rules, bool customerDob)
    {
        bool On(string rule) => rules.Contains(rule);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, customerDob ? new PartialDate(2004, 6, 1) : null, ["TW"],
            On(Id) ? new Document("TW_NATIONAL_ID", "A123456789") : null, null, null, null, [], []);
        List<ProfileRole> roles = [];
        // 10 years old at a dated role: under 14.
        if (On(Age)) roles.Add(new ProfileRole("經理", Org, new PartialDate(2015, 1, 1)));
        // 18 years old on 2022-12-31, when adulthood was 20.
        if (On(Role)) roles.Add(new ProfileRole("董事", Org, new PartialDate(2022, 12, 31)));
        var female = On(Sex);
        // The national ID three positions from the customer's, valid, its gender digit the Profile's own.
        IReadOnlyList<Document>? documents = On(Id) ? [new Document("TW_NATIONAL_ID", female ? "A223456772" : "A124556788")] : null;
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), female ? Gender.Female : Gender.Male, ["張文華"],
            On(Dob) ? [new PartialDate(1950, 1, 1)] : [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], roles, [], null, [], [],
            Documents: documents,
            // The death more than two years before the customer's birth.
            DateOfDeath: On(Death) ? new PartialDate(2001, 1, 1) : null);
        // 60 at the report date 2020-01-01, where the customer was 15.
        IReadOnlyList<NewsItem> news = On(Stated) ? [new NewsItem(new("1"), "DOC1", "標題", "某報", new PartialDate(2020, 1, 1), "張文華（60歲）涉嫌詐欺。")] : [];
        return IdentityDecisionPolicy.Decide(s, p, news, AsOf);
    }
}
