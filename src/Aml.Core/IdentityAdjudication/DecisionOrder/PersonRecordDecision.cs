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
        if (SourceSuspect()) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.SourceQualityDowngrade, .. notesCode]);
        var againstAnyMatch = AgainstAnyMatch();
        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, reasonCodes: []);
        if (documentMatch && !againstAnyMatch) return Match(DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement);

        var nameBirth = DirectNameBirthMatch.Read(pair, e, rules.NameFrequency);
        if (nameBirth?.Note is { } note) e = e.With(e[EvidenceGroup.Name] with { Note = note });
        if (nameBirth is { Match: true }) return Match(DirectNameBirthMatch.Reason);

        if (DirectDocumentBirthMatch.Holds(pair.Real, e, recorded))
        {
            e = e.With(e[EvidenceGroup.Document] with { Note = DirectDocumentBirthMatch.DocumentNote(s.Document!) });
            return Match(DirectDocumentBirthMatch.Reason, ReasonCodes.UniqueIdentifierAgreement);
        }

        var stage3 = ByStage3(nameBirth, documentMatch, againstAnyMatch);
        return s.IsEntity ? stage3 : ByWeight(stage3, nameBirth);
    }

    private IdentityResult Match(params string[] reasons) => new(e, null, null, IdentityDecision.Match, reasons);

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
        return new IdentityResult(e, null, outcome.Row, outcome.Decision, reasons)
        {
            StrongWithoutConcludingRule = !againstAnyMatch && outcome.Decision == IdentityDecision.ProbableMatch
                && outcome.Row is Stage3Rows.UniqueIdentifier or Stage3Rows.StrongSupport,
        };
    }

    private IdentityResult ByWeight(IdentityResult stage3, DirectNameBirthMatch.Outcome? nameBirth)
    {
        List<string> reasons = [.. stage3.ReasonCodes];
        var weighed = new WeighedPair(FellegiSunter.Weigh(e, pair.Real.Kept, rules), e, p, pair.Ids.Suspect, rules.MatchWeight);
        var weightMatch = MatchByWeight.Holds(weighed, [.. reasons, .. recorded, .. notesGaps]);
        var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(s, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
        if (weightMatch && nameBirth is null && !birthRefused) return Match([ReasonCodes.FsWeightMatch, .. reasons]) with { MatchWeight = weighed.Weight };
        if (weightMatch && (birthRefused || nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined })) reasons.Add(DirectNameBirthMatch.NotMet);
        reasons.AddRange(notesGaps.Where(c => !reasons.Contains(c)));
        return AgainstByWeight(stage3, weighed, reasons);
    }

    private static IdentityResult AgainstByWeight(IdentityResult stage3, WeighedPair weighed, List<string> reasons)
    {
        var noMatch = NoMatchByWeight.Holds(weighed);
        var oneDocument = noMatch && NoMatchByWeight.NegativesRestOnOneDocument(weighed);
        if (noMatch && !oneDocument)
            return new IdentityResult(stage3.Evidence, null, stage3.Stage3Row, IdentityDecision.NoMatch, [ReasonCodes.FsWeightNoMatch, .. reasons]) { MatchWeight = weighed.Weight };
        if (oneDocument) reasons.Add(ReasonCodes.FsWeightNegativesOneDocument);
        if (stage3.Decision == IdentityDecision.Review && NoMatchByWeight.AgainstWithoutSupport(weighed)) reasons.Add(ReasonCodes.EvidenceAgainstWithoutSupport);
        return stage3 with { ReasonCodes = reasons, MatchWeight = weighed.Weight };
    }
}
