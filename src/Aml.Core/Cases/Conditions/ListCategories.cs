using Aml.Core.PartiesAndLists;

namespace Aml.Core.Cases.Conditions;

/// <summary>Which list type and risk categories the vendor's source categories and keywords name.</summary>
internal static class ListCategories
{
    internal const string PepCategory = "Politically Exposed";
    internal const string RcaCategory = "Relative or Close Associate";
    private const string SipCategory = "Special Interest Person";

    private static readonly Dictionary<string, string> SipRiskCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Financial Crime"] = "FINANCIAL_CRIME",
        ["Tax Crime"] = "TAX_CRIME",
        ["Trafficking"] = "TRAFFICKING",
        ["Human Trafficking"] = "HUMAN_TRAFFICKING",
        ["Narcotics"] = "DRUG_TRAFFICKING",
        ["Drug Trafficking"] = "DRUG_TRAFFICKING",
        ["Organised Crime"] = "ORGANISED_CRIME",
        ["Terror"] = "TERRORISM",
        ["Terrorism"] = "TERRORISM",
        ["Corruption"] = "CORRUPTION",
        ["Bribery & Corruption"] = "BRIBERY",
        ["Money Laundering"] = "MONEY_LAUNDERING",
        ["Fraud"] = "FRAUD",
        ["War Crimes"] = "WAR_CRIMES",
        ["Cybercrime"] = "CYBERCRIME",
        ["Environmental Crime"] = "ENVIRONMENTAL_CRIME",
        ["Corporate Crime"] = "CORPORATE_CRIME",
    };

    private static readonly Dictionary<string, string> KeywordRiskCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fraud"] = "FRAUD",
        ["Tax Evasion"] = "TAX_EVASION",
        ["Bribery"] = "BRIBERY",
        ["Corruption"] = "CORRUPTION",
        ["Forgery"] = "FORGERY",
        ["Breach of Trust"] = "BREACH_OF_TRUST",
        ["Money Laundering"] = "MONEY_LAUNDERING",
    };

    internal static List<string> AdverseMediaRiskCategories(SourceProfile profile) =>
        SipCrimeRisks(profile).Concat(KeywordRisks(profile)).Distinct().ToList();

    private static IEnumerable<string> SipCrimeRisks(SourceProfile profile)
    {
        foreach (var c in profile.Categories)
            if (MapCategory(c) == ListType.AdverseMedia && c.Subcategory is { } sub && SipRiskCategories.TryGetValue(sub, out var r))
                yield return r;
    }

    private static IEnumerable<string> KeywordRisks(SourceProfile profile) =>
        profile.Keywords.Select(k => KeywordRiskCategories.GetValueOrDefault(k)).OfType<string>();

    internal static ListType MapCategory(SourceCategory c)
    {
        var cat = c.Category;
        if (cat.StartsWith(SipCategory, StringComparison.OrdinalIgnoreCase)) return SipListType(c.Subcategory);
        if (cat.StartsWith(PepCategory, StringComparison.OrdinalIgnoreCase)) return ListType.Pep;
        if (cat.StartsWith(RcaCategory, StringComparison.OrdinalIgnoreCase)) return ListType.Rca;
        if (cat.StartsWith("Sanction", StringComparison.OrdinalIgnoreCase)) return ListType.Sanction;
        if (cat.StartsWith("State Owned", StringComparison.OrdinalIgnoreCase) || cat.StartsWith("State Invested", StringComparison.OrdinalIgnoreCase)) return ListType.Sie;
        if (cat.StartsWith("Adverse Media", StringComparison.OrdinalIgnoreCase)) return ListType.AdverseMedia;
        if (NamesOfficialList(cat)) return ListType.OtherOfficialList;
        return ListType.Unknown;
    }

    private static ListType SipListType(string? subcategory) => subcategory switch
    {
        null => ListType.Unknown,
        var s when NamesOfficialList(s) => ListType.OtherOfficialList,
        var s when SipRiskCategories.ContainsKey(s) => ListType.AdverseMedia,
        _ => ListType.Unknown,
    };

    private static bool NamesOfficialList(string s) =>
        s.Contains("Official List", StringComparison.OrdinalIgnoreCase) || s.Contains("Exclusion List", StringComparison.OrdinalIgnoreCase);
}
