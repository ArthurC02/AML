using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;

namespace Aml.Core.Cases.Conditions;

internal static class PredicateOffences
{
    internal static AmlRelevance Relevance(IReadOnlyList<string> risks, AmlRelevanceStated? stated, SourceProfile profile) =>
        stated is { NamedInNonPredicateConduct: true, MentionsPredicateOffence: false } && risks.Count == 0
        && ((profile.AllegationCountries ?? []).Count > 0 || stated.DatelineStatesJurisdiction)
            ? AmlRelevance.Unrelated : AmlRelevance.Uncertain;

    internal static bool IsUnrelatedAdverseMedia(SourceCondition condition) => condition.Type == ListType.AdverseMedia && condition.AmlRelevance == AmlRelevance.Unrelated;
}
