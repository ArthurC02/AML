using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

public static class IdentityDecisionPolicy
{
    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, IdentityRules? rules = null) =>
        Decide(s, p, news, PairTexts.ReadNews(p, news), asOf, rules);

    internal static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf = null,
        IdentityRules? rules = null)
    {
        if (stated.Count != news.Count)
            throw new ArgumentException($"One stated reading per news item is needed: {stated.Count} readings for {news.Count} items.", nameof(stated));
        var pair = CandidatePair.Of(s, p, news, stated, asOf);
        rules ??= IdentityRules.Default;
        var result = Decide(pair, rules);
        if (!s.IsEntity && p.IsPersonRecord)
            result = result with
            {
                MatchWeight = result.MatchWeight ?? FellegiSunter.Weigh(result.Evidence, pair.Subject, pair.Profile, rules),
                MissingKeyFields = EvidenceBuilder.MissingKeyFields(pair.Profile, result.Evidence),
            };
        return pair.Findings.Count == 0 ? result : result with { Findings = pair.Findings.Distinct().ToList() };
    }

    private static IdentityResult Decide(CandidatePair pair, IdentityRules rules)
    {
        var weights = rules.MatchWeight;
        var (s, p, ids) = (pair.Subject, pair.Profile, pair.Ids);
        var e = EvidenceBuilder.Build(pair);
        if (!p.IsPersonRecord)
            return EntityDecision.Decide(pair, new Dictionary<EvidenceGroup, Evidence>(e));
        var gate = HardConflictGate.Check(pair, e);
        if (gate is { } hard)
            return HardConflictGate.Decision(pair, TemporalConsistency.WithoutAgeHint(pair, e), hard);
        var notesBirth = HardConflictGate.NotesBirthFacts(pair, e);
        List<string> notesCode = notesBirth is null ? [] : [ReasonCodes.NotesBirthDateConflict];
        if (notesBirth is { } born)
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.DateOfBirth] = EvidenceBuilder.WithNotesBirth(e[EvidenceGroup.DateOfBirth], s, born) };

        if (HardConflictGate.SuspectDeathDate(p) || !s.IsEntity && HardConflictGate.DeathFlagContradictsDate(p)
            || ids.Suspect && e[EvidenceGroup.Document].Status != ComparisonStatus.Conflict)
            return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.SourceQualityDowngrade, .. notesCode]);

        var deathBeforeOpening = HardConflictGate.DeathBeforeAccountOpening(s, p);
        List<string> recorded = deathBeforeOpening ? [ReasonCodes.DeathBeforeAccountOpening] : [];
        var notesGaps = PairNotes.NotesGaps(pair);
        List<string> againstMatch = [.. recorded, .. notesGaps];
        var againstAnyMatch = !DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: []) || DirectDocumentMatch.Against(e, againstMatch).Count > 0
            || EvidenceBuilder.IsUnsettled(e[EvidenceGroup.Document]) || HardConflictGate.DeathFlagContradictsDate(p);

        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, hardConflict: null, reasonCodes: []);
        List<string> blockedBy = documentMatch ? DirectDocumentMatch.Against(e, againstMatch) : [];
        if (documentMatch && !againstAnyMatch)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);

        var nameBirth = DirectNameBirthMatch.Read(pair, e, recorded, rules.NameFrequency);
        if (nameBirth?.Note is { } note) e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Name] = e[EvidenceGroup.Name] with { Note = note } };
        if (nameBirth is { Match: true })
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectNameBirthMatch.Reason]);

        if (DirectDocumentBirthMatch.Holds(s, p, e, recorded, pair.Supplied))
        {
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Document] = e[EvidenceGroup.Document] with { Note = DirectDocumentBirthMatch.DocumentNote(s.Document!) } };
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentBirthMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);
        }

        var deathFirst = deathBeforeOpening && !HardConflictGate.HasStrongSupport(e);
        var (row, decision, code) = Stage3Table.Row(e, deathFirst);
        var strong = !againstAnyMatch && decision == IdentityDecision.ProbableMatch && row is Stage3Rows.UniqueIdentifier or Stage3Rows.StrongSupport;
        var reasons = Stage3Table.Reasons(pair, e, row, code, deathFirst, [.. blockedBy, .. notesCode, .. nameBirth is null ? [] : recorded], nameBirth);
        if (s.IsEntity) return new IdentityResult(e, null, row, decision, reasons) { StrongWithoutConcludingRule = strong };

        var weight = FellegiSunter.Weigh(e, s, p, rules);
        var weightMatch = MatchByWeight.Holds(weight, e, p, ids.Suspect, weights, [.. reasons, .. againstMatch]);
        var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(s, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
        if (weightMatch && nameBirth is null && !birthRefused)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.FsWeightMatch, .. reasons]) { MatchWeight = weight };
        if (weightMatch && (birthRefused || nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined })) reasons.Add(DirectNameBirthMatch.NotMet);
        reasons.AddRange(notesGaps.Where(c => !reasons.Contains(c)));
        var weightNoMatch = NoMatchByWeight.Holds(weight, e, p, ids.Suspect, weights);
        var oneDocument = weightNoMatch && NoMatchByWeight.NegativesRestOnOneDocument(weight, e, weights);
        if (weightNoMatch && !oneDocument)
            return new IdentityResult(e, null, row, IdentityDecision.NoMatch, [ReasonCodes.FsWeightNoMatch, .. reasons]) { MatchWeight = weight };
        if (oneDocument) reasons.Add(ReasonCodes.FsWeightNegativesOneDocument);
        if (decision == IdentityDecision.Review && NoMatchByWeight.AgainstWithoutSupport(weight, e, p, ids.Suspect, weights))
            reasons.Add(ReasonCodes.EvidenceAgainstWithoutSupport);
        return new IdentityResult(e, null, row, decision, reasons) { MatchWeight = weight, StrongWithoutConcludingRule = strong };
    }

    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? EntityDecision.TaxRegistration(s) : null }.OfType<Document>()];
}
