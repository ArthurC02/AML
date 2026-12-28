using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

public static class IdentityDecisionPolicy
{
    public static IdentityResult Decide(ScreenedPair supplied, IdentityRules rules)
    {
        IdentityResult result;
        var pair = CandidatePair.Of(supplied);
        var e = EvidenceBuilder.Build(pair);
        if (!pair.Profile.IsPersonRecord) result = EntityDecision.Decide(pair, new Dictionary<EvidenceGroup, Evidence>(e));
        else if (HardConflictGate.Check(pair, e) is { } hard) result = HardConflictGate.Decision(pair, TemporalConsistency.WithoutAgeHint(pair, e), hard);
        else result = new PersonRecordDecision(pair, EvidenceBuilder.WithNotesBirth(e, pair.Subject, HardConflictGate.NotesBirthFacts(pair, e)), rules).Decide();
        if (!pair.Subject.IsEntity && pair.Profile.IsPersonRecord) result = Explained(result, pair, rules);
        return pair.Findings.Count == 0 ? result : result with { Findings = pair.Findings.Distinct().Select(f => f.ToString()).ToList() };
    }

    private static IdentityResult Explained(IdentityResult result, CandidatePair pair, IdentityRules rules)
    {
        var weighed = result.MatchWeight is null ? result.Weighed(FellegiSunter.Weigh(result.Evidence, pair.Real.Kept, rules)) : result;
        return weighed with { MissingKeyFields = EvidenceBuilder.MissingKeyFields(pair.Profile, result.Evidence) };
    }

    public static IReadOnlyList<PartyIdentification> SearchIdentifications(ScreenedSubject s) =>
        [.. new[] { s.Identification, s.IsEntity ? EntityDecision.TaxRegistration(s) : null }.OfType<PartyIdentification>()];
}
