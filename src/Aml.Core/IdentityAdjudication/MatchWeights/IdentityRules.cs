using Aml.Core.IdentityAdjudication.DirectMatches;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

public sealed record IdentityRules
{
    public IdentityRules(NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null) =>
        (NameFrequency, MatchWeight) = (nameFrequency ?? NameFrequencyPolicy.Default, matchWeight ?? FellegiSunterParameters.Default);

    public static IdentityRules Default { get; } = new();

    public NameFrequencyPolicy NameFrequency { get; init; }

    public FellegiSunterParameters MatchWeight { get; init; }
}
