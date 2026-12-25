using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

internal static class NoMatchByWeight
{
    internal static bool Holds(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights) =>
        weights.NoMatchAtOrBelow is { } threshold && w.Total <= threshold
        && w.Terms.Count(t => t.Weight <= weights.InformativeNegativeWeight) >= weights.MinimumNegativeGroups
        && !e.Values.Any(v => v.IsSupport && v.Strength >= weights.NoMatchBlockingSupport)
        && SourcesSound(e, p, suspectNationalIds);

    internal static bool AgainstWithoutSupport(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights) =>
        AgainstBesideName(w, e, weights).Count > 0 && !e.Values.Any(v => v.IsSupport) && SourcesSound(e, p, suspectNationalIds);

    internal static bool NegativesRestOnOneDocument(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, FellegiSunterParameters weights)
    {
        var negatives = AgainstBesideName(w, e, weights);
        if (negatives.Count == 0 || negatives.Exists(v => !FellegiSunter.StatedGroups.Contains(v.Group) && v.Sources is null)) return false;
        if (negatives.Exists(v => v.Sources is not { Count: > 0 } || v.Sources.Any(string.IsNullOrWhiteSpace))) return true;
        return negatives[0].Sources!.Any(d => negatives.TrueForAll(v => v.Sources!.Contains(d, StringComparer.Ordinal)));
    }

    private static List<Evidence> AgainstBesideName(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, FellegiSunterParameters weights) =>
        w.Terms.Where(t => t.Restates is null && t.Weight <= weights.InformativeNegativeWeight)
            .Select(t => e.GetValueOrDefault(FellegiSunter.GroupOf(t.Level))).OfType<Evidence>()
            .Where(v => v.Group != EvidenceGroup.Name).ToList();

    private static bool SourcesSound(IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds) =>
        !suspectNationalIds && !HardConflictGate.SharedSourceQualityConcern(p, e) && !MatchByWeight.BirthDateUncertain(e, p);
}
