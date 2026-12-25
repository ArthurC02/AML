using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;

namespace Aml.Core.Cases.Conditions;

internal static class PredicateOffences
{
    internal static AmlRelevance Relevance(IReadOnlyList<string> risks, AmlRelevanceStated? stated, SourceProfile p) =>
        stated is { NamedInNonPredicateConduct: true, MentionsPredicateOffence: false } && risks.Count == 0
        && ((p.AllegationCountries ?? []).Count > 0 || stated.DatelineStatesJurisdiction)
            ? AmlRelevance.Unrelated : AmlRelevance.Uncertain;

    internal static bool IsUnrelatedAdverseMedia(SourceCondition c) => c.Type == ListType.AdverseMedia && c.AmlRelevance == AmlRelevance.Unrelated;
}
