using Aml.Core.IdentityAdjudication.DirectMatches;

namespace Aml.Core.IdentityAdjudication.MatchWeights;

public sealed record IdentityRules(NameFrequencyPolicy NameFrequency, FellegiSunterParameters MatchWeight)
{
    public static IdentityRules Default { get; } = new(NameFrequencyPolicy.Default, FellegiSunterParameters.Default);
}
