using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DirectDocumentMatch))]
public class DirectDocumentConditionTests
{
    private const string Rule = "DIRECT_DOCUMENT_MATCH";

    [Fact]
    public void The_predicate_refuses_a_source_quality_downgrade_on_its_own()
    {
        var p = Listed() with { Identifications = [NationalId] };
        var evidence = EvidenceBuilder.Build(Customer() with { Identification = NationalId }, p);
        Assert.True(DirectDocumentMatch.Holds(p, evidence, reasonCodes: []));
        Assert.Empty(DirectDocumentMatch.Against(evidence, []));
        Assert.False(DirectDocumentMatch.Holds(p, evidence, reasonCodes: [SourceQualityDowngrade]));
    }

    [Theory]
    [InlineData("Chang Wen-hua", "Wen-hua Chang", "TW")]
    [InlineData("Nguyễn Văn An", "Nguyen Van An", "VN")]
    [InlineData("Chang Wen-hua", "Zhang Wenhua", "TW")]
    public void A_disclosed_name_relaxation_matches_beside_an_agreeing_document(string name, string listed, string country)
    {
        var s = Customer(name) with { Nationalities = [country], Identification = Passport };
        var p = Listed(listed) with { Citizenship = [country], DatesOfBirth = [new PartialDate(1980)], Identifications = [Passport] };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((Match, Rule), (r.Decision, r.ReasonCodes[0]));
    }

    [Theory]
    [InlineData("Chang○ Wen-Hua", "Chang Wen-Hua", Partial)]
    [InlineData("UNKNOWN", "UNKNOWN", SubjectMissing)]
    public void A_name_that_is_not_a_value_never_lets_an_agreeing_document_match(string name, string listed, ComparisonStatus status)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(name) with { Identification = Passport }, Listed(listed) with { Identifications = [Passport] });
        Assert.Equal((ProbableMatch, status), (r.Decision, r.Evidence[EvidenceGroup.Name].Status));
    }

    [Theory]
    [InlineData(null, "TW")]
    [InlineData(Gender.Male, "")]
    [InlineData(null, "")]
    public void A_gender_or_nationality_the_Profile_lacks_does_not_keep_an_agreeing_document_from_matching(Gender? gender, string country)
    {
        var p = Listed() with { Gender = gender, Citizenship = country is "" ? [] : [country], Identifications = [Passport] };
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = Passport }, p);
        Assert.Equal((Match, null), (r.Decision, r.HardConflict));
        Assert.Equal([Rule, UniqueIdentifierAgreement], r.ReasonCodes);
    }

    [Fact]
    public void A_document_type_of_no_one_person_never_matches()
    {
        var card = new PartyIdentification("FAMILY_CARD", "F0938271", "TW");
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = card }, Listed() with { Identifications = [card] });
        Assert.Equal((Review, Stage3Rows.PartialSupport), (r.Decision, r.Stage3Row));
        Assert.DoesNotContain(Rule, r.ReasonCodes);
    }

    [Fact]
    public void A_stated_gender_without_a_Profile_one_is_a_conflict_group_and_blocks_the_match()
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = Passport }, Listed() with { Gender = null, Identifications = [Passport] }, News("張文華（女）"));
        Assert.Equal((ProbableMatch, Stage3Rows.UniqueIdentifier), (r.Decision, r.Stage3Row));
        Assert.Contains(r.Evidence.Values, e => e.Direction == Direction.Conflict);
    }

    [Fact]
    public void A_death_before_the_Profiles_own_birth_is_a_finding_and_holds_the_pair_at_review()
    {
        var p = Listed() with { Identifications = [Passport], DatesOfBirth = [new PartialDate(1981, 5, 20)], DateOfDeath = new PartialDate(1980, 12, 1) };
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = Passport }, p);
        Assert.Equal(Review, r.Decision);
        Assert.Equal([SourceQualityDowngrade], r.ReasonCodes);
        Assert.Equal(["FIELD_CONFLICT:Date of Death"], r.Findings);
    }
}
