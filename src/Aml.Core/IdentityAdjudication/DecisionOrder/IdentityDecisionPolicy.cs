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

/// <summary>The identity decision, in the order of docs/domain/identity-rules.md#order-of-the-decision.</summary>
public static class IdentityDecisionPolicy
{
    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
        Decide(s, p, news is null ? [] : [news], asOf);

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, IdentityRules? rules = null) =>
        Decide(s, p, news, PairTexts.ReadNews(p, news), asOf, rules);

    /// <summary>From stated readings made elsewhere, one per item; that each was read for the Profile's names is trusted, not checked.</summary>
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
        // A far birth date the notes state stays PROFILE_MISSING, so no rule reads it as a DOB; it blocks every automatic MATCH.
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
        // Not handed to the two direct birth matches: they need a Profile DOB of its own, where the notes rules give no gap.
        var notesGaps = PairNotes.NotesGaps(pair);
        List<string> againstMatch = [.. recorded, .. notesGaps];
        // identity-rules.md#strong-counter-evidence, and screening-and-sources.md#leaning-of-a-review: what refuses the document match and the leaning.
        var againstAnyMatch = !DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: []) || DirectDocumentMatch.Against(e, againstMatch).Count > 0
            || EvidenceBuilder.IsUnsettled(e[EvidenceGroup.Document]) || HardConflictGate.DeathFlagContradictsDate(p);

        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, hardConflict: null, reasonCodes: []);
        // Strong counter-evidence the rules record without a conflict status keeps the pair on stage 3, said in its codes.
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
        // Where the name and birth match applies, a death before the opening is read whatever the support (identity-rules.md#death-before-account-opening).
        var reasons = Stage3Table.Reasons(pair, e, row, code, deathFirst, [.. blockedBy, .. notesCode, .. nameBirth is null ? [] : recorded], nameBirth);
        if (s.IsEntity) return new IdentityResult(e, null, row, decision, reasons) { StrongWithoutConcludingRule = strong };

        var weight = FellegiSunter.Weigh(e, s, p, rules);
        var weightMatch = MatchByWeight.Holds(weight, e, p, ids.Suspect, weights, [.. reasons, .. againstMatch]);
        // The direct name and birth match applied and refused the pair, or its birth date is a 1 January: either closes the weight's MATCH; the row decides.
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

    /// <summary>docs/feature/identity-adjudication.md#the-list-search-of-a-case.</summary>
    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? EntityDecision.TaxRegistration(s) : null }.OfType<Document>()];
}
