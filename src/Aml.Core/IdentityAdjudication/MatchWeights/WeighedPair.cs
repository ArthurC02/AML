using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

internal sealed record WeighedPair(MatchWeight Weight, ComparedPair Pair, FellegiSunterParameters Parameters)
{
    internal static WeighedPair Of(ComparedPair pair, IdentityRules rules) =>
        new(FellegiSunter.Weigh(pair.Evidence, pair.Candidate.Kept, rules), pair, rules.MatchWeight);

    internal bool MatchHolds() =>
        Parameters.MatchAtOrAbove is { } threshold && Weight.Total >= threshold
        && Pair.Evidence.Values.Any(v => v.IsSupport && v.Strength >= Parameters.MatchSupportStrength && Parameters.DiscriminatingGroups.Contains(v.Group))
        && !Pair.BlocksMatch()
        && !Weight.Terms.Any(WeighsAgainst)
        && SourcesSound();

    internal bool NoMatchHolds() => EnoughWeighsAgainst() && !NegativesRestOnOneDocument();

    internal bool NoMatchIsClosedByOneDocument() => EnoughWeighsAgainst() && NegativesRestOnOneDocument();

    internal bool AgainstWithoutSupport() => AgainstBesideName().Count > 0 && !Pair.Evidence.HasSupport() && SourcesSound();

    internal bool NegativesRestOnOneDocument()
    {
        var negatives = AgainstBesideName();
        if (negatives.Count == 0 || negatives.Exists(v => !FellegiSunter.StatedGroups.Contains(v.Group) && v.Sources is null)) return false;
        if (negatives.Exists(v => v.Sources is not { Count: > 0 } || v.Sources.Any(string.IsNullOrWhiteSpace))) return true;
        return negatives[0].Sources!.Any(d => negatives.TrueForAll(v => v.Sources!.Contains(d, StringComparer.Ordinal)));
    }

    private bool EnoughWeighsAgainst() =>
        Parameters.NoMatchAtOrBelow is { } threshold && Weight.Total <= threshold
        && Weight.Terms.Count(WeighsAgainst) >= Parameters.MinimumNegativeGroups
        && !Pair.Evidence.HasSupport(Parameters.NoMatchBlockingSupport)
        && !Pair.Evidence.HasStrongSupport()
        && SourcesSound();

    private List<Evidence> AgainstBesideName() =>
        Weight.Terms.Where(t => t.Restates is null && WeighsAgainst(t))
            .Select(t => Pair.Evidence.GetValueOrDefault(FellegiSunter.GroupOf(t.Level))).OfType<Evidence>()
            .Where(v => v.Group != EvidenceGroup.Name).ToList();

    private bool WeighsAgainst(MatchWeightTerm term) => term.Weight <= Parameters.InformativeNegativeWeight;

    private bool SourcesSound() =>
        !Pair.Candidate.Ids.Suspect && !Pair.Profile.IsSuspect()
        && !Pair.Evidence.DateOfBirth.IsAYearConversionApart() && !BirthDateComparison.AreScattered(Pair.Profile);
}
