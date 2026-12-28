using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record CandidatePair(RealDates.Pair Real, PairTexts Texts, NationalIds Ids, List<Finding> Findings)
{
    internal ScreenedSubject Subject => Real.Subject;

    internal SourceProfile Profile => Real.Profile;

    internal static CandidatePair Of(ScreenedPair supplied)
    {
        var real = RealDates.Keep(supplied);
        var findings = real.Findings.ToList();
        if (RealDates.SuspectDeathChronology(real.Profile)) findings.Add(Finding.Of(SharedKernel.Findings.FieldConflict, SharedKernel.Findings.DateOfDeathField));
        var readsNotes = PairNotes.NotesRead(real.Subject, real.Profile);
        var notes = readsNotes ? NotesEvents.Read(real.Profile.Notes!, PairNotes.LatinNames(real.Profile), supplied.AsOf) : null;
        if (readsNotes && notes is null) findings.Add(Finding.NotesUnparseable);
        return new(real, new(PairTexts.Items(real.Kept, findings), notes), NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), findings);
    }
}
