using System.Text.RegularExpressions;
using Aml.Core.Subjects;
using static Aml.Core.Screening.SourceConditions;

namespace Aml.Core.Screening;

/// <summary>Which PEP and RCA subtypes are in statutory scope and when the PEP is a former one.</summary>
public static partial class PepScope
{
    // ponytail: PEP subtypes read from the category's subcategory text; the approved source fields arrive with GC-04.
    internal static string? PepType(SourceProfile p, ListType type, DateOnly today)
    {
        bool Says(params string[] words) => Subcategories(p, type).Any(s => words.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (!OutsideStatutoryScope(p) && Says("Family", "Relative", "Spouse", "Child", "Parent", "Sibling")) return PepFamily;
        if (Says("Associate")) return PepCloseAssociate;
        if (type == ListType.Rca) return RcaUnconfirmed;
        return IsFormerPep(p, ownRoles: true, today) ? FormerPep : null;
    }

    private static IEnumerable<string> Subcategories(SourceProfile p, ListType type)
    {
        var prefix = type == ListType.Pep ? ListCategories.PepCategory : ListCategories.RcaCategory;
        return p.Categories.Where(c => c.Category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(c => c.Subcategory).OfType<string>();
    }

    private static IEnumerable<string> PepAndRcaSubcategories(SourceProfile p) =>
        Subcategories(p, ListType.Pep).Concat(Subcategories(p, ListType.Rca));

    /// <summary>
    /// A PEP who has left office (認定標準第 5 條): a Former or Inactive subcategory or, for the PEP's own Profile, every
    /// role ended; an RCA's own roles say nothing about the PEP's office. Still a HIT; lasting influence is the
    /// FORMER_PEP_INFLUENCE pending check, with no fixed cooling-off period.
    /// </summary>
    // ponytail: "every role ended" reads all roles, not only public functions; approved PEP role fields arrive with GC-04.
    public static bool IsFormerPep(SourceProfile p, bool ownRoles, DateOnly asOf) =>
        HasFormerSubcategory(p) || (ownRoles && AllRolesEndedBefore(p, asOf));

    private static bool HasFormerSubcategory(SourceProfile p) =>
        PepAndRcaSubcategories(p).Any(s => s.Contains("Former", StringComparison.OrdinalIgnoreCase) || s.Contains("Inactive", StringComparison.OrdinalIgnoreCase));

    private static bool AllRolesEndedBefore(SourceProfile p, DateOnly today) =>
        p.Roles.Count > 0 && p.Roles.All(r => r.To is { } to && to.LatestDay < today);

    // ponytail: relation words in the subcategory text. 認定標準第 6 條 family: first-degree relatives by blood or marriage,
    // siblings, spouse or cohabiting partner, and the spouse's siblings. A named relation beyond that (cousin, uncle,
    // grandchild …) is outside the statutory scope; an unnamed "Family Member" / "Relative" is not judged here.
    private static readonly string[] OutsideScopeRelations =
        ["Cousin", "Uncle", "Aunt", "Nephew", "Niece", "Grand", "堂兄", "堂弟", "堂姊", "堂姐", "堂妹", "堂哥", "堂嫂", "堂伯", "表兄", "表弟", "表姊", "表姐", "表妹", "表哥", "表嫂", "表伯", "表親",
        "叔", "伯父", "伯母", "姑", "舅", "姨", "姪", "甥", "祖父", "祖母", "孫"];

    // 認定標準第 6 條 covers the spouse's siblings; a form that can also name a parent's sibling (大舅, 大姑) is not judged out of
    // scope, unless a following 媽, 母, 父, 丈, 公 or 婆 makes it one (大舅媽, 大姑丈).
    [GeneratedRegex("(?:小叔|小姑|大姑|小舅|大舅|小姨|大姨)(?![媽母父丈公婆])")]
    private static partial Regex SpouseSiblingForm();

    internal static bool OutsideStatutoryScope(SourceProfile p) =>
        PepAndRcaSubcategories(p).Select(s => SpouseSiblingForm().Replace(s, " "))
            .Any(s => OutsideScopeRelations.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
}
