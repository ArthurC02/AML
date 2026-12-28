using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record CandidatePair(ScreenedPair Supplied, ScreenedPair Kept, PairTexts Texts, IReadOnlyList<Finding> Findings)
{
    internal NationalIds Ids { get; } = NationalIds.Of(Kept.Subject, Kept.Profile);

    internal ScreenedSubject Subject => Kept.Subject;

    internal SourceProfile Profile => Kept.Profile;

    internal static CandidatePair Of(ScreenedPair supplied)
    {
        var (kept, dropped) = RealDates.Keep(supplied);
        var findings = dropped.ToList();
        if (kept.Profile.HasImpossibleDateOfDeath()) findings.Add(Finding.Of(SharedKernel.Findings.FieldConflict, SharedKernel.Findings.DateOfDeathField));
        var readsNotes = kept.ReadsNotes();
        var notes = readsNotes ? NotesEvents.Read(kept.Profile.Notes!, kept.Profile.LatinNames(), kept.AsOf) : null;
        if (readsNotes && notes is null) findings.Add(Finding.NotesUnparseable);
        var news = PairTexts.Items(kept, findings);
        findings.AddRange(StatedAgeCheck.InvalidAges(news));
        return new(supplied, kept, new(news, notes), findings);
    }

    internal static CandidatePair WithoutTexts(ScreenedPair supplied)
    {
        var (kept, dropped) = RealDates.Keep(supplied);
        return new(supplied, kept, new([], null), dropped);
    }

    internal List<string> NotesGaps()
    {
        List<string> gaps = [];
        if (!Kept.ReadsNotes()) return gaps;
        if (Findings.Contains(Finding.NotesUnparseable)) gaps.Add(SharedKernel.Findings.NotesUnparseable);
        if (Profile.Findings.Contains(Finding.NotesTruncated)) gaps.Add(SharedKernel.Findings.NotesTruncated);
        return gaps;
    }

    internal static bool IsNotesGap(string code) => code is SharedKernel.Findings.NotesUnparseable or SharedKernel.Findings.NotesTruncated;
}
