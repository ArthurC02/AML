using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal sealed class PersonRecordDecision(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> built, IdentityRules rules)
{
    private readonly ScreenedSubject s = pair.Subject;
    private readonly SourceProfile p = pair.Profile;
    private readonly List<string> notesCode = EvidenceBuilder.NotesBirthDiffers(built) ? [ReasonCodes.NotesBirthDateConflict] : [];
    private readonly List<string> recorded = HardConflictGate.RecordedReasons(pair.Subject, pair.Profile);
    private readonly List<string> notesGaps = PairNotes.NotesGaps(pair);
    private IReadOnlyDictionary<EvidenceGroup, Evidence> e = built;

    internal IdentityResult Decide()
    {
        if (SourceSuspect()) return IdentityResult.HeldForSuspectRecord(e, notesCode);
        var againstAnyMatch = AgainstAnyMatch();
        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, reasonCodes: []);
        if (documentMatch && !againstAnyMatch) return IdentityResult.MatchedDirectly(e, IdentityBasis.DirectDocument);

        var nameBirth = DirectNameBirthMatch.Read(pair, e, rules.NameFrequency);
        if (nameBirth?.Note is { } note) e = e.With(e[EvidenceGroup.Name] with { Note = note });
        if (nameBirth is { Match: true }) return IdentityResult.MatchedDirectly(e, IdentityBasis.DirectNameBirth);

        if (DirectDocumentBirthMatch.Holds(pair.Real, e, recorded))
        {
            e = e.With(e[EvidenceGroup.Document] with { Note = DirectDocumentBirthMatch.IdentificationNote(s.Identification!) });
            return IdentityResult.MatchedDirectly(e, IdentityBasis.DirectDocumentBirth);
        }

        var stage3 = ByStage3(nameBirth, documentMatch, againstAnyMatch);
        return s.IsEntity ? stage3 : ByWeight(stage3, nameBirth);
    }

    private bool SourceSuspect() =>
        HardConflictGate.SuspectDeathDate(p) || !s.IsEntity && HardConflictGate.DeathFlagContradictsDate(p)
        || pair.Ids.Suspect && e[EvidenceGroup.Document].Status != ComparisonStatus.Conflict;

    private bool AgainstAnyMatch() =>
        !DirectDocumentMatch.NothingAgainst(p, e, reasonCodes: []) || AgainstMatch().Count > 0
        || EvidenceBuilder.IsUnsettled(e[EvidenceGroup.Document]) || HardConflictGate.DeathFlagContradictsDate(p);

    private List<string> AgainstMatch() => DirectDocumentMatch.Against(e, [.. recorded, .. notesGaps]);

    private IdentityResult ByStage3(DirectNameBirthMatch.Outcome? nameBirth, bool documentMatch, bool againstAnyMatch)
    {
        var outcome = Stage3Table.Row(e, deathFirst: recorded.Count > 0 && !HardConflictGate.HasStrongSupport(e));
        var reasons = Stage3Table.Reasons(pair, e, outcome);
        List<string> held = [.. documentMatch ? AgainstMatch() : [], .. notesCode, .. nameBirth is null ? [] : recorded];
        reasons.AddRange(held.Distinct().Where(c => !reasons.Contains(c)));
        if (Stage3Table.NoBilateralDirectIdentifier(pair)) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Common }) reasons.Add(DirectNameBirthMatch.CommonName);
        var stage3 = IdentityResult.AtStage3(e, outcome.Row, reasons);
        return againstAnyMatch ? stage3 : stage3.WithNothingAgainst();
    }

    private IdentityResult ByWeight(IdentityResult stage3, DirectNameBirthMatch.Outcome? nameBirth)
    {
        var weighed = new WeighedPair(FellegiSunter.Weigh(e, pair.Real.Kept, rules), e, p, pair.Ids.Suspect, rules.MatchWeight);
        var weightMatch = MatchByWeight.Holds(weighed, [.. stage3.ReasonCodes, .. recorded, .. notesGaps]);
        var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(s, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
        if (weightMatch && nameBirth is null && !birthRefused) return stage3.MatchedByWeight(weighed.Weight);
        var notMet = weightMatch && (birthRefused || nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined });
        return AgainstByWeight(stage3.Noting([.. notMet ? [DirectNameBirthMatch.NotMet] : Array.Empty<string>(), .. notesGaps]), weighed);
    }

    private static IdentityResult AgainstByWeight(IdentityResult stage3, WeighedPair weighed)
    {
        var noMatch = NoMatchByWeight.Holds(weighed);
        var oneDocument = noMatch && NoMatchByWeight.NegativesRestOnOneDocument(weighed);
        if (noMatch && !oneDocument) return stage3.ExcludedByWeight(weighed.Weight);
        List<string> notes = [];
        if (oneDocument) notes.Add(ReasonCodes.FsWeightNegativesOneDocument);
        if (stage3.Decision == IdentityDecision.Review && NoMatchByWeight.AgainstWithoutSupport(weighed)) notes.Add(ReasonCodes.EvidenceAgainstWithoutSupport);
        return stage3.Noting(notes).Weighed(weighed.Weight);
    }
}
