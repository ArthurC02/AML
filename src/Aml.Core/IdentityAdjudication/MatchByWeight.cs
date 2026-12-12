using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

/// <summary>docs/domain/identity-rules.md#match-by-the-weight; the refusal of the direct name and birth match is the caller's to check.</summary>
internal static class MatchByWeight
{
    internal static bool Holds(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights, IReadOnlyList<string> codes) =>
        weights.MatchAtOrAbove is { } threshold && w.Total >= threshold
        && e.Values.Any(v => v.IsSupport && v.Strength >= weights.MatchSupportStrength && weights.DiscriminatingGroups.Contains(v.Group))
        && DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, codes) && DirectDocumentMatch.Against(e, codes).Count == 0
        && !Stage3Table.IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
        && !w.Terms.Any(t => t.Weight <= weights.InformativeNegativeWeight)
        && !suspectNationalIds && !HardConflictGate.SuspectSourceRecord(p)
        && !BirthDateUncertain(e, p);

    internal static bool BirthDateUncertain(IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p) =>
        EvidenceBuilder.CalendarYearPattern(e) || EvidenceBuilder.ProfileDatesScattered(p);
}
