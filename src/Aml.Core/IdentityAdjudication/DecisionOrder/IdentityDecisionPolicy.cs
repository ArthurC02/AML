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

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, NameFrequencyPolicy? nameFrequency = null,
        FellegiSunterParameters? matchWeight = null) =>
        Decide(s, p, news, PairTexts.ReadNews(p, news), asOf, nameFrequency, matchWeight);

    /// <summary>From stated readings made elsewhere, one per item; that each was read for the Profile's names is trusted, not checked.</summary>
    internal static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        if (stated.Count != news.Count)
            throw new ArgumentException($"One stated reading per news item is needed: {stated.Count} readings for {news.Count} items.", nameof(stated));
        var pair = CandidatePair.Of(s, p, news, stated, asOf);
        var weights = matchWeight ?? FellegiSunterParameters.Default;
        var result = Decide(pair, nameFrequency ?? NameFrequencyPolicy.Default, weights);
        if (result.MatchWeight is null && !s.IsEntity && p.IsPersonRecord)
            result = result with { MatchWeight = FellegiSunter.Weigh(result.Evidence, pair.Subject, pair.Profile, weights, nameFrequency) };
        return pair.Findings.Count == 0 ? result : result with { Findings = pair.Findings.Distinct().ToList() };
    }

    private static IdentityResult Decide(CandidatePair pair, NameFrequencyPolicy nameFrequency, FellegiSunterParameters weights)
    {
        var (s, p, ids) = (pair.Subject, pair.Profile, pair.Ids);
        var e = EvidenceBuilder.Build(s, p, pair.News, pair.Texts, ids, pair.Findings);
        if (!p.IsPersonRecord)
            return EntityDecision.Decide(pair, new Dictionary<EvidenceGroup, Evidence>(e));
        // A far birth date the notes state stays PROFILE_MISSING, so no rule reads it as a DOB; it blocks every automatic MATCH.
        var gate = HardConflictGate.Check(s, p, e, pair.News, pair.Texts, ids, pair.AsOf);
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

        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, hardConflict: null, reasonCodes: []);
        // Strong counter-evidence the rules record without a conflict status keeps the pair on stage 3, said in its codes.
        List<string> blockedBy = documentMatch ? DirectDocumentMatch.Against(e, againstMatch) : [];
        if (documentMatch && blockedBy.Count == 0)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);

        var nameBirth = DirectNameBirthMatch.Read(pair, e, recorded, nameFrequency);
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
        // Where the name and birth match applies, a death before the opening is read whatever the support (identity-rules.md#death-before-account-opening).
        var reasons = Stage3Table.Reasons(pair, e, row, code, deathFirst, [.. blockedBy, .. notesCode, .. nameBirth is null ? [] : recorded], nameBirth);
        if (s.IsEntity) return new IdentityResult(e, null, row, decision, reasons);

        var weight = FellegiSunter.Weigh(e, s, p, weights, nameFrequency);
        var weightMatch = MatchByWeight.Holds(weight, e, p, ids.Suspect, weights, [.. reasons, .. againstMatch]);
        if (weightMatch && nameBirth is null)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.FsWeightMatch, .. reasons]) { MatchWeight = weight };
        // The direct name and birth match applied and refused the pair: that closes the weight's MATCH; the row decides.
        if (weightMatch && nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined }) reasons.Add(DirectNameBirthMatch.NotMet);
        reasons.AddRange(notesGaps.Where(c => !reasons.Contains(c)));
        var weightNoMatch = NoMatchByWeight.Holds(weight, e, p, ids.Suspect, weights);
        var oneDocument = weightNoMatch && NoMatchByWeight.NegativesRestOnOneDocument(weight, e, weights);
        if (weightNoMatch && !oneDocument)
            return new IdentityResult(e, null, row, IdentityDecision.NoMatch, [ReasonCodes.FsWeightNoMatch, .. reasons]) { MatchWeight = weight };
        if (oneDocument) reasons.Add(ReasonCodes.FsWeightNegativesOneDocument);
        if (decision == IdentityDecision.Review && NoMatchByWeight.AgainstWithoutSupport(weight, e, p, ids.Suspect, weights))
            reasons.Add(ReasonCodes.EvidenceAgainstWithoutSupport);
        return new IdentityResult(e, null, row, decision, reasons) { MatchWeight = weight };
    }

    /// <summary>docs/feature/identity-adjudication.md#the-list-search-of-a-case.</summary>
    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? EntityDecision.TaxRegistration(s) : null }.OfType<Document>()];
}
