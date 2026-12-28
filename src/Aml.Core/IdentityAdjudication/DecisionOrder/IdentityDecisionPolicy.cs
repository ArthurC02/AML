using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

public static class IdentityDecisionPolicy
{
    public static IdentityResult Decide(ScreenedPair supplied, IdentityRules rules)
    {
        var pair = ComparedPair.Of(CandidatePair.Of(supplied));
        var result = pair.Profile.IsPersonRecord ? new PersonRecordDecision(pair, rules).Decide() : new EntityDecision(pair).Decide();
        if (!pair.Subject.IsEntity && pair.Profile.IsPersonRecord) result = Explained(result, pair, rules);
        var findings = pair.Candidate.Findings;
        return findings.Count == 0 ? result : result with { Findings = findings.Distinct().Select(f => f.ToString()).ToList() };
    }

    private static IdentityResult Explained(IdentityResult result, ComparedPair pair, IdentityRules rules)
    {
        var weighed = result.MatchWeight is null ? result.Weighed(FellegiSunter.Weigh(result.Evidence, pair.Candidate.Kept, rules)) : result;
        return weighed with { MissingKeyFields = pair.MissingKeyFields() };
    }
}
