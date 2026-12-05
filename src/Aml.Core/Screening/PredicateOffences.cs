using Aml.Core.Subjects;

namespace Aml.Core.Screening;

/// <summary>Whether the named Profile person's conduct is unrelated to money laundering under Article 22 ②.</summary>
internal static class PredicateOffences
{
    /// <summary>
    /// Article 22 ② input: UNRELATED needs a jurisdiction (the Profile's allegation countries or the text's dateline) and
    /// non-predicate conduct by the named Profile person, with no predicate offence in the text and no predicate risk
    /// category on the Profile; otherwise, and without news (<paramref name="stated"/> null), UNCERTAIN.
    /// </summary>
    internal static AmlRelevance Relevance(IReadOnlyList<string> risks, AmlRelevanceStated? stated, SourceProfile p) =>
        stated is { NamedInNonPredicateConduct: true, MentionsPredicateOffence: false } && risks.Count == 0
        && ((p.AllegationCountries ?? []).Count > 0 || stated.DatelineStatesJurisdiction)
            ? AmlRelevance.Unrelated : AmlRelevance.Uncertain;

    /// <summary>An ADVERSE_MEDIA condition about conduct unrelated to money laundering (Article 22 ②): it is set aside.</summary>
    internal static bool IsUnrelatedAdverseMedia(SourceCondition c) => c.Type == ListType.AdverseMedia && c.AmlRelevance == AmlRelevance.Unrelated;
}
