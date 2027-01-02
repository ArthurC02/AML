using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.IdentityAdjudication;

[Integration(typeof(HardConflictGate), Rule = "identity-rules.md#hard-conflict-gate")]
public class GateOrderTests
{
    private const string Death = "death";
    private const string Age = "age";
    private const string Dob = "dob";
    private const string Stated = "stated";
    private const string Sex = "gender";
    private const string Id = "id";
    private const string Role = "role";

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
        var s = PairInputs.Customer() with { DateOfBirth = customerDob ? new(2004, 6, 1) : null, Identification = On(Id) ? PairInputs.NationalId : null };
        List<ProfileRole> roles = [];
        if (On(Age)) roles.Add(new ProfileRole("經理", PairInputs.Org, new PartialDate(2015, 1, 1)));
        if (On(Role)) roles.Add(new ProfileRole("董事", PairInputs.Org, new PartialDate(2022, 12, 31)));
        var (gender, listedId) = On(Sex) ? (Gender.Female, "A223456772") : (Gender.Male, "A124556788");
        var p = PairInputs.Listed() with
        {
            Gender = gender,
            DatesOfBirth = On(Dob) ? [new(1950, 1, 1)] : [],
            Roles = roles,
            Identifications = On(Id) ? [new("TW_NATIONAL_ID", listedId)] : null,
            DateOfDeath = On(Death) ? new(2001, 1, 1) : null,
        };
        return IdentityDecisionPolicy.Decide(s, p, On(Stated) ? PairInputs.News("張文華（60歲）涉嫌詐欺。", new(2020, 1, 1)) : null);
    }
}
