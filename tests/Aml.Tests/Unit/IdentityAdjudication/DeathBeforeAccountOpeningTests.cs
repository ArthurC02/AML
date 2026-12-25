using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy))]
public class DeathBeforeAccountOpeningTests
{
    private static readonly PartialDate Opened = new(2015, 3, 2);

    private static ScreenedSubject Customer(PartialDate? opened) =>
        new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []) { AccountOpenedOn = opened };

    private static SourceProfile Profile(PartialDate? death, params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], DateOfDeath: death);

    private static bool Signals(IdentityResult r) => r.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening);

    [Theory]
    [InlineData("2015-03-01", "2015-03-02", "", true)]
    [InlineData("2015-03-02", "2015-03-02", "", false)]
    [InlineData("2010", "2015-03-02", "", true)]
    [InlineData("2015", "2015-03-02", "", false)]
    [InlineData("2010-06-01", null, "", false)]
    [InlineData(null, "2015-03-02", "", false)]
    [InlineData("2010-06-01", "2015-03-02", "related", false)]
    [InlineData("2010-06-01", "2015-03-02", "entity", false)]
    [InlineData("2010-06-01", "2015-03-02", "high", true)]
    [InlineData("2010-06-01", "2015-03-02", "high:張文華明", false)]
    public void A_death_before_the_account_opening_is_recorded_and_never_concludes(string? death, string? opened, string variant, bool signals)
    {
        var s = Customer(PartialDate.Parse(opened));
        if (variant == "related") s = s with { Role = SubjectRole.RelatedParty, Relationship = "配偶" };
        var p = Profile(PartialDate.Parse(death));
        if (variant == "entity") p = p with { RecordType = "Entity" };
        if (variant.StartsWith("high", StringComparison.Ordinal)) p = p with { DatesOfBirth = [new PartialDate(1980, 5, 20)] };
        if (variant.StartsWith("high:", StringComparison.Ordinal)) p = p with { Names = [variant[5..]] };
        var r = IdentityDecisionPolicy.Decide(s, p, []);
        Assert.Equal((signals, (string?)null), (Signals(r), r.HardConflict));
        if (variant.StartsWith("high", StringComparison.Ordinal)) Assert.Equal(Strength.High, r.Evidence[EvidenceGroup.DateOfBirth].Strength);
        if (signals || variant.StartsWith("high:", StringComparison.Ordinal)) Assert.Equal(variant == "high" ? IdentityDecision.ProbableMatch : IdentityDecision.Review, r.Decision);
    }

    [Theory]
    [InlineData("張文華")]
    [InlineData("阮彥澄")]
    public void Where_the_name_and_birth_match_applies_the_death_is_among_the_reasons(string name)
    {
        var p = Profile(new PartialDate(2010, 6, 1), new PartialDate(1980, 5, 20)) with { Names = [name] };
        var r = IdentityDecisionPolicy.Decide(Customer(Opened) with { Names = [name] }, p, []);
        Assert.Equal((IdentityDecision.ProbableMatch, (string?)null), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.ConsistentAtAvailablePrecision, ReasonCodes.DeathBeforeAccountOpening], r.ReasonCodes);
    }

    [Fact]
    public void A_death_before_the_customers_birth_stands_alone_and_concludes()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(Opened), Profile(new PartialDate(1970, 1, 2)), []);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.DeathBeforeCustomerBirth), (r.Decision, r.HardConflict));
        Assert.Equal([ReasonCodes.DeathBeforeCustomerBirth], r.ReasonCodes);
    }
}
