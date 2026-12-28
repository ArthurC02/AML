using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

internal static class MatchByWeight
{
    internal static bool Holds(WeighedPair pair, IReadOnlyList<string> codes)
    {
        var (w, e, p, suspectNationalIds, weights) = pair;
        return weights.MatchAtOrAbove is { } threshold && w.Total >= threshold
            && e.Values.Any(v => v.IsSupport && v.Strength >= weights.MatchSupportStrength && weights.DiscriminatingGroups.Contains(v.Group))
            && DirectDocumentMatch.NothingAgainst(p, e, codes) && DirectDocumentMatch.Against(e, codes).Count == 0
            && !EvidenceBuilder.IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
            && !w.Terms.Any(t => t.Weight <= weights.InformativeNegativeWeight)
            && !suspectNationalIds && !HardConflictGate.SuspectSourceRecord(p)
            && !pair.BirthDateUncertain;
    }
}
