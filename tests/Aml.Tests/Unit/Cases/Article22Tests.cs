using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DispositionPolicy))]
public class Article22Tests
{
    private static DispositionRecommendation Recommend(string[] subjectNationality, string[] profileCitizenship, IdentityDecision decision,
        params SourceCondition[] conditions)
    {
        var subject = Subject() with { Nationalities = subjectNationality };
        var profile = Profile("Politically Exposed Person") with { Citizenship = profileCitizenship };
        return DispositionPolicy.Recommend(new(subject, profile, [], TestDates.AsOf), conditions, Identity(decision));
    }

    private static SourceCondition Condition(ListType type, AmlRelevance? relevance = null) => ScreenedPair.Condition(type, relevance: relevance);

    [Theory]
    [InlineData("TW", "VN")]
    [InlineData("VN", "TW")]
    public void Article_22_1_never_applies_when_either_side_is_taiwanese(string subject, string profile)
    {
        var d = Recommend([subject], [profile], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Null(d.Recommendation);
        Assert.DoesNotContain(DispositionPolicy.ConfirmNationality, d.PendingVerifications);
    }

    [Fact]
    public void Article_22_1_with_missing_or_ambiguous_nationality_needs_confirmation()
    {
        var missing = Recommend([], ["VN"], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Null(missing.Recommendation);
        Assert.Equal(DispositionPolicy.ConfirmNationality, missing.PendingVerifications[0]);
        var ambiguous = Recommend(["VN"], ["MYANMAR (BURMA)"], IdentityDecision.Review, Condition(ListType.Pep));
        Assert.Null(ambiguous.Recommendation);
        Assert.Equal(DispositionPolicy.ConfirmNationality, ambiguous.PendingVerifications[0]);
    }

    [Fact]
    public void Article_22_2_sets_aside_only_the_unrelated_adverse_media_condition()
    {
        var alone = Recommend(["TW"], ["TW"], IdentityDecision.Review, Condition(ListType.AdverseMedia, AmlRelevance.Unrelated));
        Assert.Equal((Recommendation.NotOnList, DispositionPolicy.AdverseUnrelated), (alone.Recommendation, alone.ReasonCodes[0]));

        var withPep = Recommend(["VN"], ["VN"], IdentityDecision.Review,
            Condition(ListType.AdverseMedia, AmlRelevance.Unrelated), Condition(ListType.Pep));
        Assert.Equal(Recommendation.OnList, withPep.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated, DispositionPolicy.ForeignPepPresumption], withPep.ReasonCodes);

        var uncertain = Recommend(["TW"], ["TW"], IdentityDecision.Review, Condition(ListType.AdverseMedia, AmlRelevance.Uncertain));
        Assert.Equal((Recommendation?)null, uncertain.Recommendation);
        Assert.Equal([DispositionPolicy.NotDetermined], uncertain.ReasonCodes);
    }

    [Theory]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "", "", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Sanction/Hit", "AdverseMedia/Hit/Unrelated" }, Recommendation.OnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "AdverseMedia/Hit/Unrelated" }, Recommendation.NotOnList, new[] { "ART22_ADVERSE_UNRELATED", "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Pep/NotHit", "AdverseMedia/NotHit" }, Recommendation.NotOnList, new[] { "ART22_NO_CONDITION_HIT" })]
    [InlineData(IdentityDecision.Match, "VN", "VN", new[] { "Pep/Unknown" }, null, new[] { "ART22_NOT_DETERMINED" })]
    [InlineData(IdentityDecision.Match, "TW", "TW", new[] { "Sanction/Hit", "Pep/Unknown" }, Recommendation.OnList, new[] { "ART22_IDENTITY_MATCH" })]
    [InlineData(IdentityDecision.ProbableMatch, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_FOREIGN_PEP_PRESUMPTION" })]
    [InlineData(IdentityDecision.Review, "VN", "VN", new[] { "Pep/Hit" }, Recommendation.OnList, new[] { "ART22_FOREIGN_PEP_PRESUMPTION" })]
    [InlineData(IdentityDecision.ProbableMatch, "TW", "TW", new[] { "Sanction/Hit" }, null, new[] { "ART22_NOT_DETERMINED" })]
    public void Article_22_default_rows_by_identity(IdentityDecision decision, string subject, string profile, string[] conditions,
        Recommendation? expected, string[] reasons)
    {
        static SourceCondition Parse(string c)
        {
            var p = c.Split('/');
            return Condition(Enum.Parse<ListType>(p[0]), p.Length > 2 ? Enum.Parse<AmlRelevance>(p[2]) : null) with { Status = Enum.Parse<ConditionStatus>(p[1]) };
        }
        string[] Nationality(string code) => code.Length == 0 ? [] : [code];

        var d = Recommend(Nationality(subject), Nationality(profile), decision, [.. conditions.Select(Parse)]);
        Assert.Equal(expected, d.Recommendation);
        Assert.Equal(reasons, d.ReasonCodes);
        Assert.DoesNotContain(DispositionPolicy.ConfirmNationality, d.PendingVerifications);
    }

    [Theory]
    [InlineData(IdentityDecision.Match, new[] { "ART22_NOT_DETERMINED" })]
    [InlineData(IdentityDecision.Review, new[] { "ART22_RULING_20261014_MAY_APPLY", "ART22_NOT_DETERMINED" })]
    public void The_2026_10_14_ruling_flag_is_never_on_a_match(IdentityDecision decision, string[] reasons)
    {
        var open = IdentityResults.Undecided().Noting([ReasonCodes.NoBilateralDirectIdentifier]);
        var identity = decision == IdentityDecision.Match ? open.MatchedByWeight(IdentityResults.Weight) : open;
        var d = DispositionPolicy.Recommend(new(Subject() with { Nationalities = ["TW"] }, Profile("Sanctions Lists"), [], TestDates.AsOf),
            [Condition(ListType.Sanction) with { Status = ConditionStatus.Unknown }], identity);
        Assert.Equal(reasons, d.ReasonCodes);
    }

    [Fact]
    public void Identity_no_match_is_not_on_list()
    {
        var d = Recommend(["TW"], ["TW"], IdentityDecision.NoMatch, Condition(ListType.AdverseMedia));
        Assert.Equal(Recommendation.NotOnList, d.Recommendation);
        Assert.Equal(["ART22_IDENTITY_NO_MATCH"], d.ReasonCodes);
    }
}
