using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DispositionPolicy))]
public class DispositionTests
{
    private static readonly SourceCondition UnmappedUnknown = Condition(ListType.Unknown, ConditionStatus.Unknown) with
    {
        Basis = ConditionBasis.Unmapped,
        ReasonCodes = [SourceConditions.UnmappedCategory],
    };

    private static DispositionRecommendation Recommend(ScreenedSubject s, SourceProfile p, params SourceCondition[] conditions) =>
        DispositionPolicy.Recommend(new(s, p, [], TestDates.AsOf), conditions, Identity());

    [Fact]
    public void An_unmapped_category_with_pep_flag_no_gives_no_presumption_and_without_flags_still_does()
    {
        var pepNo = Condition(ListType.Pep, ConditionStatus.NotHit) with { Basis = ConditionBasis.Flag };
        var s = Subject("VN");
        var p = ForeignProfile(new SourceCategory("Special Interest Person (SIP)", null));
        Assert.DoesNotContain(DispositionPolicy.ForeignPepPresumption, Recommend(s, p, UnmappedUnknown, pepNo).ReasonCodes);
        Assert.Equal(Recommendation.OnList, Recommend(s, p, UnmappedUnknown).Recommendation);
    }

    [Fact]
    public void Article_22_2_gives_no_recommendation_while_an_unknown_sanction_remains()
    {
        var unrelated = Condition(ListType.AdverseMedia, relevance: AmlRelevance.Unrelated);
        var unknown = Recommend(Subject(), Profile("Sanctions Lists"), unrelated, Condition(ListType.Sanction, ConditionStatus.Unknown));
        Assert.Null(unknown.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated, DispositionPolicy.NotDetermined], unknown.ReasonCodes);

        var notHit = Recommend(Subject(), Profile("Sanctions Lists"), unrelated, Condition(ListType.Sanction, ConditionStatus.NotHit));
        Assert.Equal(Recommendation.NotOnList, notHit.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated], notHit.ReasonCodes);
    }

    [Theory]
    [InlineData("Pep", false, false, "Person", "EMPLOYMENT_RELEVANCE,IDENTITY_CHECK")]
    [InlineData("Pep", true, false, "Person", "EMPLOYMENT_RELEVANCE")]
    [InlineData("Pep,Rca", false, false, "Person", "EMPLOYMENT_RELEVANCE")]
    [InlineData("Pep,AdverseMedia", false, false, "Person", "EMPLOYMENT_RELEVANCE,REGION_RELEVANCE,IDENTITY_CHECK,JUDGMENT_PARTY_IDENTITY")]
    [InlineData("AdverseMedia", false, false, "Entity", "REGION_RELEVANCE")]
    [InlineData("Unknown", false, false, "Person", "EMPLOYMENT_RELEVANCE,REGION_RELEVANCE,JUDGMENT_PARTY_IDENTITY")]
    [InlineData("Sanction", false, true, "Person", "JUDGMENT_PARTY_IDENTITY")]
    [InlineData("Sanction", false, false, "Person", "")]
    public void Pending_verifications_table(string types, bool dob, bool news, string recordType, string expected)
    {
        var profile = Profile("Politically Exposed Person") with { DatesOfBirth = dob ? [new PartialDate(1980, 5, 20)] : [], RecordType = recordType };
        var conditions = types.Split(',').Select(t => Condition(Enum.Parse<ListType>(t))).ToList();
        NewsItem[] attached = news ? [new("DOC1", "標題", "某報", null, "張文華涉案。")] : [];
        Assert.Equal(expected, string.Join(",", DispositionPolicy.Recommend(new(Subject(), profile, attached, TestDates.AsOf), conditions, Identity()).PendingVerifications));
    }

    [Fact]
    public void An_unmapped_nationality_keeps_the_foreign_pep_presumption_off()
    {
        var profile = ForeignProfile(new SourceCategory("Politically Exposed Person", null));
        Assert.Equal(Recommendation.OnList, Recommend(Subject("VN"), profile, Condition(ListType.Pep)).Recommendation);
        var ambiguous = Recommend(Subject("VN") with { Findings = Found.Of("AMBIGUOUS:國籍 2") }, profile, Condition(ListType.Pep));
        Assert.DoesNotContain(DispositionPolicy.ForeignPepPresumption, ambiguous.ReasonCodes);
    }

    [Fact]
    public void Another_flag_no_does_not_stop_an_unmapped_category_from_counting_as_possible_pep() =>
        Assert.Equal(Recommendation.OnList,
            Recommend(Subject("VN"), ForeignProfile(), UnmappedUnknown, Condition(ListType.AdverseMedia, ConditionStatus.NotHit) with { Basis = ConditionBasis.Flag }).Recommendation);

    [Fact]
    public void An_undecided_blacklist_type_is_not_a_possible_pep()
    {
        var undecided = Condition(ListType.Unknown, ConditionStatus.Unknown) with { Basis = ConditionBasis.Flag, ReasonCodes = [SourceConditions.BlacklistTypeUndecided] };
        var d = Recommend(Subject("VN"), ForeignProfile(), undecided);
        Assert.Null(d.Recommendation);
        Assert.Equal([DispositionPolicy.NotDetermined], d.ReasonCodes);
    }

    [Fact]
    public void An_ambiguous_finding_on_the_other_field_leaves_nationality_classified() =>
        Assert.Equal(Recommendation.OnList, Recommend(Subject("VN") with { Gender = null, DateOfBirth = null, Findings = Found.Of("AMBIGUOUS:Citizenship") },
            ForeignProfile() with { Findings = Found.Of("AMBIGUOUS:國籍") }, Condition(ListType.Pep)).Recommendation);

    [Theory]
    [InlineData("Atlantis")]
    [InlineData("ZZ")]
    public void A_nationality_value_that_names_no_country_needs_confirming(string value)
    {
        var d = Recommend(Subject("VN", value), ForeignProfile(), Condition(ListType.Pep));
        Assert.Null(d.Recommendation);
        Assert.Equal([DispositionPolicy.ConfirmNationality, DispositionPolicy.EmploymentRelevance, DispositionPolicy.IdentityCheck], d.PendingVerifications);
    }

    [Fact]
    public void Conditions_that_are_all_not_hit_with_no_other_reason_resolve_nothing()
    {
        var d = Recommend(Subject("TW"), ForeignProfile(), Condition(ListType.Pep, ConditionStatus.NotHit));
        Assert.Null(d.Recommendation);
        Assert.Equal([DispositionPolicy.NotDetermined], d.ReasonCodes);
    }
}
