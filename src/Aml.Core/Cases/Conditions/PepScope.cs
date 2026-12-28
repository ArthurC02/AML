using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using static Aml.Core.Cases.Conditions.SourceConditions;

namespace Aml.Core.Cases.Conditions;

public static partial class PepScope
{
    internal static string? PepType(SourceProfile profile, ListType type, DateOnly today)
    {
        bool Says(params string[] words) => Subcategories(profile, type).Any(s => words.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (!OutsideStatutoryScope(profile) && Says("Family", "Relative", "Spouse", "Child", "Parent", "Sibling")) return PepFamily;
        if (Says("Associate")) return PepCloseAssociate;
        if (type == ListType.Rca) return RcaUnconfirmed;
        return IsFormerPep(profile, today) ? FormerPep : null;
    }

    private static IEnumerable<string> Subcategories(SourceProfile profile, ListType type)
    {
        var prefix = type == ListType.Pep ? ListCategories.PepCategory : ListCategories.RcaCategory;
        return profile.Categories.Where(c => c.Category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(c => c.Subcategory).OfType<string>();
    }

    private static IEnumerable<string> PepAndRcaSubcategories(SourceProfile profile) =>
        Subcategories(profile, ListType.Pep).Concat(Subcategories(profile, ListType.Rca));

    public static bool IsFormerPep(SourceProfile profile, DateOnly asOf) => HasFormerSubcategory(profile) || AllRolesEndedBefore(profile, asOf);

    public static bool HasFormerSubcategory(SourceProfile profile) =>
        PepAndRcaSubcategories(profile).Any(s => s.Contains("Former", StringComparison.OrdinalIgnoreCase) || s.Contains("Inactive", StringComparison.OrdinalIgnoreCase));

    private static bool AllRolesEndedBefore(SourceProfile profile, DateOnly today) =>
        profile.Roles.Count > 0 && profile.Roles.All(r => r.To is { } to && to.LatestDay < today);

    private static readonly string[] OutsideScopeRelations =
        ["Cousin", "Uncle", "Aunt", "Nephew", "Niece", "Grand", "堂兄", "堂弟", "堂姊", "堂姐", "堂妹", "堂哥", "堂嫂", "堂伯", "表兄", "表弟", "表姊", "表姐", "表妹", "表哥", "表嫂", "表伯", "表親",
        "叔", "伯父", "伯母", "姑", "舅", "姨", "姪", "甥", "祖父", "祖母", "孫"];

    [GeneratedRegex("(?:小叔|小姑|大姑|小舅|大舅|小姨|大姨)(?![媽母父丈公婆])")]
    private static partial Regex SpouseSiblingForm();

    internal static bool OutsideStatutoryScope(SourceProfile profile) =>
        PepAndRcaSubcategories(profile).Select(s => SpouseSiblingForm().Replace(s, " "))
            .Any(s => OutsideScopeRelations.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
}
