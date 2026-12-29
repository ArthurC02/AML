using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(HardConflictGate), Rule = "identity-rules.md#hard-conflict-gate")]
public class DeathBeforeBirthTests
{
    [Theory]
    [InlineData("1980-05-20", "1970", true)]
    [InlineData("1980-05-20", "1978-05-19", true)]
    [InlineData("1980-05-20", "1978-05-20", false)]
    [InlineData("1980", "1977", true)]
    [InlineData("1980", "1978", false)]
    [InlineData("1980", "1979", false)]
    [InlineData("1980-05-20", "1980", false)]
    [InlineData("1980-05-20", "1980-05", false)]
    [InlineData("1980", "1980-03-01", false)]
    public void A_death_more_than_two_years_before_the_customers_birth_concludes_no_match(string born, string died, bool concludes)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = Date(born) }, Listed() with { DateOfDeath = Date(died) });
        Assert.Equal(concludes ? (NoMatch, DeathBeforeCustomerBirth, null) : (Review, null, Stage3Rows.NoSupport), (r.Decision, r.HardConflict, r.Stage3Row));
        if (concludes) Assert.Equal([DeathBeforeCustomerBirth], r.ReasonCodes);
    }

    private static readonly SourceProfile Dead = Listed() with { DateOfDeath = new PartialDate(1970) };

    public static TheoryData<string, SourceProfile> Doubted() => new()
    {
        { "unparseable Profile value", Dead with { Findings = [Finding.Of(Findings.Unparseable, "Date of Birth")] } },
        { "death before the Profile's own birth date", Dead with { DatesOfBirth = [new PartialDate(1980)] } },
        { "Profile marked not deceased", Dead with { Deceased = false } },
        { "scattered Profile birth dates", Dead with { DatesOfBirth = [new PartialDate(1950), new PartialDate(1960)] } },
    };

    [Theory]
    [MemberData(nameof(Doubted))]
    public void A_doubtful_record_holds_the_death_rule_at_review(string doubt, SourceProfile p)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), p);
        Assert.Equal((doubt, Review, DeathBeforeCustomerBirth, (int?)null), (doubt, r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([DeathBeforeCustomerBirth, SourceQualityDowngrade], r.ReasonCodes);
    }

    [Fact]
    public void The_death_rule_never_applies_to_an_entity()
    {
        ScreenedSubject firm = Customer() with { PartyType = "法人" };
        var r = IdentityDecisionPolicy.Decide(firm, Dead);
        Assert.Equal((Review, null, Stage3Rows.NoSupport), (r.Decision, r.HardConflict, r.Stage3Row));
        var record = IdentityDecisionPolicy.Decide(Customer(), Dead with { RecordType = "Entity" });
        Assert.Equal((Review, null, (int?)null), (record.Decision, record.HardConflict, record.Stage3Row));
        Assert.Equal([NonPersonSubjectReview], record.ReasonCodes);
    }
}
