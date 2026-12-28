using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class PairNotes
{
    internal static bool NotesRead(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth is not null && p.DatesOfBirth.Count == 0 && p.Notes is not null && LatinNames(p).Count > 0;

    internal static List<string> LatinNames(SourceProfile p) => [.. p.Names.Where(n => n.Any(char.IsAsciiLetter))];

    internal static List<string> NotesGaps(CandidatePair pair)
    {
        var gaps = new List<string>();
        if (!NotesRead(pair.Subject, pair.Profile)) return gaps;
        if (pair.Findings.Contains(Finding.NotesUnparseable)) gaps.Add(Findings.NotesUnparseable);
        if (pair.Profile.Findings.Contains(Finding.NotesTruncated)) gaps.Add(Findings.NotesTruncated);
        return gaps;
    }
}
