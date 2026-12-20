using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

/// <summary>A Profile's notes, read for a pair whose Profile has no birth date; list data, so outside the news adapter's skip (AML0014).</summary>
internal static class PairNotes
{
    /// <summary>Null where no notes rule can use the notes; notes that cannot be read add <see cref="Findings.NotesUnparseable"/>, which blocks the MATCH paths.</summary>
    internal static NotesEvents.Reading? ReadNotes(ScreenedSubject s, SourceProfile p, DateOnly? asOf = null, List<string>? findings = null)
    {
        if (!NotesRead(s, p)) return null;
        var reading = NotesEvents.Read(p.Notes!, LatinNames(p), asOf);
        if (reading is null) findings?.Add(Findings.NotesUnparseable);
        return reading;
    }

    private static bool NotesRead(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth is not null && p.DatesOfBirth.Count == 0 && p.Notes is not null && LatinNames(p).Count > 0;

    private static List<string> LatinNames(SourceProfile p) => [.. p.Names.Where(n => n.Any(char.IsAsciiLetter))];

    /// <summary>Notes the rules read but could not read whole (fail closed): the unread part may state a far birth date.</summary>
    internal static List<string> NotesGaps(CandidatePair pair)
    {
        var gaps = new List<string>();
        if (!NotesRead(pair.Subject, pair.Profile)) return gaps;
        if (pair.Findings.Contains(Findings.NotesUnparseable)) gaps.Add(Findings.NotesUnparseable);
        if (pair.Profile.Findings.Contains(Findings.NotesTruncated)) gaps.Add(Findings.NotesTruncated);
        return gaps;
    }
}
