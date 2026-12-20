using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's notes: the text under its ProfileNotes heading, capped, and its labelled parts.</summary>
internal static partial class ProfileNotesReader
{
    [GeneratedRegex("(?<![^\\s])(Last Reviewed Date|Record Status|Comments|Keywords|People mentioned|Companies mentioned|Associated Entity Details|Profile)\\s*[:：]")]
    private static partial Regex NoteLabel();

    // Compacted before the cap, so blank lines, indentation and padding cost nothing against it.
    internal static ProfileNotes? Read(ProfileSections.NotesLines? lines, ProfileId profileId, List<string> findings)
    {
        var raw = TextSpacing.CompactNotes(string.Join('\n', lines?.Lines ?? []));
        if (lines is null || raw.Length == 0) return null;
        if (raw.Length > ProfileExportReader.MaxNotesCharacters)
        {
            raw = TextCharacters.Head(raw, ProfileExportReader.MaxNotesCharacters);
            findings.Add(Findings.NotesTruncated);
        }
        // Wrapped lines are one text: the parts are read on the lines joined with a space.
        var flat = raw.Replace('\n', ' ');
        var labels = NoteLabel().Matches(flat);
        var parts = new List<ProfileNotePart>();
        var before = flat[..(labels.Count > 0 ? labels[0].Index : flat.Length)].Trim();
        if (before.Length > 0) parts.Add(new(null, before));
        for (var i = 0; i < labels.Count; i++)
        {
            var from = labels[i].Index + labels[i].Length;
            var to = i + 1 < labels.Count ? labels[i + 1].Index : flat.Length;
            parts.Add(new(labels[i].Groups[1].Value, flat[from..to].Trim()));
        }
        return new ProfileNotes(raw, $"名單資料_{profileId}.txt:{lines.FirstLine}", parts);
    }
}
