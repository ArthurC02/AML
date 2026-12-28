using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions))]
public class CategoryMappingTests
{
    [Theory]
    [InlineData("State Owned Enterprise", null, ListType.Sie)]
    [InlineData("State Invested Enterprise", null, ListType.Sie)]
    [InlineData("Official List", null, ListType.OtherOfficialList)]
    [InlineData("Exclusion List", null, ListType.OtherOfficialList)]
    [InlineData("Special Interest Person (SIP)", "Official List", ListType.OtherOfficialList)]
    [InlineData("Special Interest Person (SIP)", "Exclusion List", ListType.OtherOfficialList)]
    [InlineData("Unclassified", null, ListType.Unknown)]
    public void Categories_map_to_list_types(string category, string? sub, ListType type) =>
        Assert.Equal(type, Assert.Single(Determine(Profile(new SourceCategory(category, sub)))).Type);

    [Theory]
    [InlineData("Financial Crime", "FINANCIAL_CRIME"), InlineData("Tax Crime", "TAX_CRIME"), InlineData("Trafficking", "TRAFFICKING")]
    [InlineData("Human Trafficking", "HUMAN_TRAFFICKING"), InlineData("Narcotics", "DRUG_TRAFFICKING"), InlineData("Drug Trafficking", "DRUG_TRAFFICKING")]
    [InlineData("Organised Crime", "ORGANISED_CRIME"), InlineData("Terror", "TERRORISM"), InlineData("Terrorism", "TERRORISM")]
    [InlineData("Corruption", "CORRUPTION"), InlineData("Bribery & Corruption", "BRIBERY"), InlineData("Money Laundering", "MONEY_LAUNDERING")]
    [InlineData("fraud", "FRAUD"), InlineData("War Crimes", "WAR_CRIMES"), InlineData("Cybercrime", "CYBERCRIME")]
    [InlineData("Environmental Crime", "ENVIRONMENTAL_CRIME"), InlineData("Corporate Crime", "CORPORATE_CRIME")]
    public void Every_sip_crime_subcategory_is_adverse_media_with_its_risk_category(string sub, string risk)
    {
        var c = Assert.Single(Determine(Profile(new SourceCategory("Special Interest Person (SIP)", sub))));
        Assert.Equal(ListType.AdverseMedia, c.Type);
        Assert.Equal([risk], c.RiskCategories);
    }

    [Theory]
    [InlineData("Fraud", "FRAUD"), InlineData("tax evasion", "TAX_EVASION"), InlineData("Bribery", "BRIBERY"), InlineData("Corruption", "CORRUPTION")]
    [InlineData("Forgery", "FORGERY"), InlineData("Breach of Trust", "BREACH_OF_TRUST"), InlineData("Money Laundering", "MONEY_LAUNDERING")]
    public void Every_risk_keyword_gives_its_risk_category(string keyword, string risk) =>
        Assert.Equal([risk], Assert.Single(Determine(Profile(new SourceCategory("Adverse Media", null)) with { Keywords = [keyword, "Other"] })).RiskCategories);

    private static SourceProfile Profile(params SourceCategory[] categories) => ForeignProfile(categories);

    private static IReadOnlyList<SourceCondition> Determine(SourceProfile p) => SourceConditions.Determine(p, false, null, TestDates.AsOf);
}
