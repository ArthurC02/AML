using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), Rule = "identity-rules.md#death-before-account-opening")]
public class DeathBeforeAccountOpeningTests
{
    private static readonly PartialDate Opened = new(2015, 3, 2);
    private static readonly PartialDate Died = new(2010, 6, 1);

    [Theory]
    [InlineData("2015-03-01", "2015-03-02", true)]
    [InlineData("2015-03-02", "2015-03-02", false)]
    [InlineData("2010", "2015-03-02", true)]
    [InlineData("2015", "2015-03-02", false)]
    [InlineData("2010-06-01", null, false)]
    [InlineData(null, "2015-03-02", false)]
    public void It_is_recorded_only_when_every_day_precedes_and_never_concludes(string? death, string? opened, bool recorded)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { AccountOpenedOn = Date(opened) }, Listed() with { DateOfDeath = Date(death) });
        Assert.Equal((recorded, null, Review, Stage3Rows.NoSupport), (r.ReasonCodes.Contains(DeathBeforeAccountOpening), r.HardConflict, r.Decision, r.Stage3Row));
    }

    [Fact]
    public void Only_the_customer_against_a_person_record_is_read()
    {
        var (s, p) = (Customer() with { AccountOpenedOn = Opened }, Listed() with { DateOfDeath = Died });
        var related = IdentityDecisionPolicy.Decide(s with { Role = SubjectRole.RelatedParty, Relationship = "配偶" }, p);
        var entity = IdentityDecisionPolicy.Decide(s, p with { RecordType = "Entity" });
        Assert.All([related, entity], r => Assert.Equal((false, null), (r.ReasonCodes.Contains(DeathBeforeAccountOpening), r.HardConflict)));
    }

    [Theory]
    [InlineData("張文華", "張文華", ProbableMatch, new[] { ConsistentAtAvailablePrecision, DeathBeforeAccountOpening })]
    [InlineData("阮彥澄", "阮彥澄", ProbableMatch, new[] { ConsistentAtAvailablePrecision, DeathBeforeAccountOpening })]
    [InlineData("張文華", "張文華明", Review, new[] { PartialSupportOnly })]
    public void Beside_an_agreeing_full_birth_date_it_is_a_reason_only_where_the_name_and_birth_match_applies(string name, string listed,
        IdentityDecision decision, string[] reasons)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(name) with { AccountOpenedOn = Opened }, Listed(listed) with { DateOfDeath = Died, DatesOfBirth = [Born] });
        Assert.Equal((decision, null, Strength.High), (r.Decision, r.HardConflict, r.Evidence[EvidenceGroup.DateOfBirth].Strength));
        Assert.Equal(reasons, r.ReasonCodes);
    }

    [Fact]
    public void A_death_before_the_customers_birth_stands_alone_and_concludes()
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { AccountOpenedOn = Opened }, Listed() with { DateOfDeath = new PartialDate(1970, 1, 2) });
        Assert.Equal((NoMatch, DeathBeforeCustomerBirth), (r.Decision, r.HardConflict));
        Assert.Equal([DeathBeforeCustomerBirth], r.ReasonCodes);
    }
}
