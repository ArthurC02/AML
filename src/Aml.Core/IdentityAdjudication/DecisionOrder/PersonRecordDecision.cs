using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal sealed class PersonRecordDecision
{
    private readonly HardConflictGate gate;
    private readonly ComparedPair pair;
    private readonly IdentityRules rules;
    private readonly Lazy<DirectNameBirthMatch.Outcome?> readNameBirth;

    internal PersonRecordDecision(ComparedPair compared, IdentityRules rules)
    {
        this.rules = rules;
        gate = new HardConflictGate(compared);
        pair = compared.WithNotesBirth();
        readNameBirth = new(() => DirectNameBirthMatch.Read(pair, rules.NameFrequency), LazyThreadSafetyMode.None);
    }

    private DirectNameBirthMatch.Outcome? NameBirth => readNameBirth.Value;

    private ComparedEvidence Shown => NameBirth?.Note is { } note ? pair.Evidence.With(pair.Evidence.Name with { Note = note }) : pair.Evidence;

    internal IdentityResult Decide() =>
        gate.Decide()
        ?? HeldForSuspectRecord()
        ?? DirectIdentificationMatch()
        ?? DirectNameAndBirthMatch()
        ?? DirectIdentificationAndBirthMatch()
        ?? ByWeight(AtStage3());

    private IdentityResult? HeldForSuspectRecord() =>
        pair.Profile.HasSuspectDateOfDeath()
        || !pair.Subject.IsEntity && pair.Profile.DeceasedFlagContradictsDate()
        || pair.Candidate.Ids.Suspect && !pair.Evidence.Conflicts(EvidenceGroup.IdentityDocument)
            ? IdentityResult.HeldForSuspectRecord(pair.Evidence, NotesBirthCode()) : null;

    private IdentityResult? DirectIdentificationMatch() =>
        DirectDocumentMatch.Holds(pair) ? IdentityResult.MatchedDirectly(pair.Evidence, IdentityBasis.DirectDocument) : null;

    private IdentityResult? DirectNameAndBirthMatch() =>
        NameBirth is { Match: true } ? IdentityResult.MatchedDirectly(Shown, IdentityBasis.DirectNameBirth) : null;

    private IdentityResult? DirectIdentificationAndBirthMatch()
    {
        if (!DirectDocumentBirthMatch.Holds(pair)) return null;
        var note = DirectDocumentBirthMatch.IdentificationNote(pair.Subject.Identification!);
        return IdentityResult.MatchedDirectly(Shown.With(pair.Evidence[EvidenceGroup.IdentityDocument] with { Note = note }), IdentityBasis.DirectDocumentBirth);
    }

    private IdentityResult AtStage3()
    {
        var outcome = Stage3Table.Row(pair);
        string[] death = NameBirth is not null && pair.Candidate.Kept.DiedBeforeAccountOpening() ? [ReasonCodes.DeathBeforeAccountOpening] : [];
        List<string> reasons = [.. Stage3Table.Reasons(pair, outcome).Union([.. DirectDocumentMatch.HeldBackBy(pair), .. NotesBirthCode(), .. death])];
        if (!pair.Candidate.Kept.HasDirectIdentifierOnBothSides()) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (NameBirth is { Verdict: DirectNameBirthMatch.Verdict.Common }) reasons.Add(ReasonCodes.CommonNameNoDirectMatch);
        var stage3 = IdentityResult.AtStage3(Shown, outcome.Row, reasons);
        return pair.BlocksMatch() ? stage3 : stage3.WithNothingAgainst();
    }

    private IdentityResult ByWeight(IdentityResult stage3)
    {
        if (pair.Subject.IsEntity) return stage3;
        var weighed = WeighedPair.Of(pair, rules);
        var onFirstOfJanuary = DirectNameBirthMatch.RestsOnFirstOfJanuary(pair);
        var reached = weighed.MatchHolds();
        if (reached && NameBirth is null && !onFirstOfJanuary) return stage3.MatchedByWeight(weighed.Weight);
        var refused = reached && (onFirstOfJanuary || NameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined });
        var noted = stage3.Noting([.. refused ? [ReasonCodes.DirectNameBirthNotMet] : Array.Empty<string>(), .. pair.NotesGaps]);
        return weighed.NoMatchHolds() ? noted.ExcludedByWeight(weighed.Weight) : Undecided(noted, weighed);
    }

    private static IdentityResult Undecided(IdentityResult stage3, WeighedPair weighed)
    {
        List<string> notes = [];
        if (weighed.NoMatchIsClosedByOneDocument()) notes.Add(ReasonCodes.FsWeightNegativesOneDocument);
        if (stage3.Decision == IdentityDecision.Review && weighed.AgainstWithoutSupport()) notes.Add(ReasonCodes.EvidenceAgainstWithoutSupport);
        return stage3.Noting(notes).Weighed(weighed.Weight);
    }

    private string[] NotesBirthCode() => pair.Evidence.DateOfBirth.DiffersFromTheNotes() ? [ReasonCodes.NotesBirthDateConflict] : [];
}
