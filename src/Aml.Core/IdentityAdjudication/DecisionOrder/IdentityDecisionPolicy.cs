using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

public static class IdentityDecisionPolicy
{
    public static IdentityResult Decide(ScreenedPair supplied, IdentityRules? rules = null) =>
        Decide(supplied, PairTexts.ReadNews(supplied.Profile, supplied.News), rules);

    internal static IdentityResult Decide(ScreenedPair supplied, IReadOnlyList<NewsStated> stated, IdentityRules? rules = null)
    {
        if (stated.Count != supplied.News.Count)
            throw new ArgumentException($"One stated reading per news item is needed: {stated.Count} readings for {supplied.News.Count} items.", nameof(stated));
        var pair = CandidatePair.Of(supplied, stated);
        rules ??= IdentityRules.Default;
        var result = Decide(pair, rules);
        if (!pair.Subject.IsEntity && pair.Profile.IsPersonRecord) result = Explained(result, pair, rules);
        return pair.Findings.Count == 0 ? result : result with { Findings = pair.Findings.Distinct().Select(f => f.ToString()).ToList() };
    }

    private static IdentityResult Explained(IdentityResult result, CandidatePair pair, IdentityRules rules)
    {
        var weighed = result.MatchWeight is null ? result.Weighed(FellegiSunter.Weigh(result.Evidence, pair.Real.Kept, rules)) : result;
        return weighed with { MissingKeyFields = EvidenceBuilder.MissingKeyFields(pair.Profile, result.Evidence) };
    }

    private static IdentityResult Decide(CandidatePair pair, IdentityRules rules)
    {
        var e = EvidenceBuilder.Build(pair);
        if (!pair.Profile.IsPersonRecord) return EntityDecision.Decide(pair, new Dictionary<EvidenceGroup, Evidence>(e));
        if (HardConflictGate.Check(pair, e) is { } hard)
            return HardConflictGate.Decision(pair, TemporalConsistency.WithoutAgeHint(pair, e), hard);
        if (HardConflictGate.NotesBirthFacts(pair, e) is { } born)
            e = e.With(EvidenceBuilder.WithNotesBirth(e[EvidenceGroup.DateOfBirth], pair.Subject, born));
        return new PersonRecordDecision(pair, e, rules).Decide();
    }

    public static IReadOnlyList<PartyIdentification> SearchIdentifications(ScreenedSubject s) =>
        [.. new[] { s.Identification, s.IsEntity ? EntityDecision.TaxRegistration(s) : null }.OfType<PartyIdentification>()];
}
