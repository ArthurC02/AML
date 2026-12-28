using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

internal static class NoMatchByWeight
{
    internal static bool Holds(WeighedPair pair)
    {
        var (w, e, _, _, weights) = pair;
        return weights.NoMatchAtOrBelow is { } threshold && w.Total <= threshold
            && w.Terms.Count(t => t.Weight <= weights.InformativeNegativeWeight) >= weights.MinimumNegativeGroups
            && !e.Values.Any(v => v.IsSupport && v.Strength >= weights.NoMatchBlockingSupport)
            && SourcesSound(pair);
    }

    internal static bool AgainstWithoutSupport(WeighedPair pair) =>
        AgainstBesideName(pair).Count > 0 && !pair.Evidence.Values.Any(v => v.IsSupport) && SourcesSound(pair);

    internal static bool NegativesRestOnOneDocument(WeighedPair pair)
    {
        var negatives = AgainstBesideName(pair);
        if (negatives.Count == 0 || negatives.Exists(v => !FellegiSunter.StatedGroups.Contains(v.Group) && v.Sources is null)) return false;
        if (negatives.Exists(v => v.Sources is not { Count: > 0 } || v.Sources.Any(string.IsNullOrWhiteSpace))) return true;
        return negatives[0].Sources!.Any(d => negatives.TrueForAll(v => v.Sources!.Contains(d, StringComparer.Ordinal)));
    }

    private static List<Evidence> AgainstBesideName(WeighedPair pair) =>
        pair.Weight.Terms.Where(t => t.Restates is null && t.Weight <= pair.Parameters.InformativeNegativeWeight)
            .Select(t => pair.Evidence.GetValueOrDefault(FellegiSunter.GroupOf(t.Level))).OfType<Evidence>()
            .Where(v => v.Group != EvidenceGroup.Name).ToList();

    private static bool SourcesSound(WeighedPair pair) =>
        !pair.SuspectNationalIds && !HardConflictGate.SharedSourceQualityConcern(pair.Profile, pair.Evidence) && !pair.BirthDateUncertain;
}
