using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

internal static class DirectDocumentMatch
{
    public const string Reason = "DIRECT_DOCUMENT_MATCH";

    /// <summary>
    /// Strong evidence against the pair that the rules record without a conflict status or let yield to a unique
    /// identifier: on the pair's reason codes or an evidence group's detail, it blocks the direct match.
    /// </summary>
    internal static readonly string[] StrongCounterEvidence =
    [
        ReasonCodes.DeathBeforeAccountOpening, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NewsBirthDateDifference,
        // Notes the pair's rules read but could not read whole: what the unread part says is unknown (fail closed).
        Findings.NotesUnparseable, Findings.NotesTruncated,
        ReasonCodes.NewsGenderDifference, ReasonCodes.AgeDifferenceAtReport,
        // A full birth date 11 years off on the same day is uncertain, not agreement: a recycled number's only brake (user, 2026-12-03).
        ReasonCodes.DobCalendarYearPattern,
    ];

    /// <summary>
    /// The measured B′ condition, before strong counter-evidence: the DOCUMENT evidence is UNIQUE support (the same number,
    /// type and country on both sides, <see cref="EvidenceBuilder.DocumentEvidence"/>), the name holds and nothing stands against.
    /// </summary>
    internal static bool Holds(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        DocumentAgrees(evidence) && NameHolds(evidence) && NothingAgainst(profile, evidence, hardConflict, reasonCodes);

    /// <summary>The DOCUMENT evidence is UNIQUE support: the same number, type and country on both sides.</summary>
    internal static bool DocumentAgrees(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence.GetValueOrDefault(EvidenceGroup.Document) is { Direction: Direction.Support, Strength: Strength.Unique };

    /// <summary>The strong counter-evidence codes on the reason codes or the evidence details, each once.</summary>
    internal static List<string> Against(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IEnumerable<string> reasonCodes) =>
        [.. reasonCodes.Concat(evidence.Values.Select(v => v.Detail).OfType<string>()).Where(StrongCounterEvidence.Contains).Distinct()];

    /// <summary>
    /// DEATH_BEFORE_ACCOUNT_OPENING and NOTES_BIRTH_DATE_CONFLICT where their facts hold
    /// (<see cref="HardConflictGate.DeathBeforeAccountOpening"/>, <see cref="HardConflictGate.NotesBirthFacts"/>), and
    /// the gaps of notes the rules read but could not read whole (<see cref="HardConflictGate.NotesGaps"/>:
    /// UNPARSEABLE:ProfileNotes, FIELD_TRUNCATED:ProfileNotes), whatever support agrees; the caller has found no gate rule
    /// for the pair.
    /// </summary>
    internal static List<string> RecordedWhateverSupport(bool deathBeforeAccountOpening, NotesEvents.Event? notesBirth, IEnumerable<string> notesGaps)
    {
        var codes = new List<string>();
        if (deathBeforeAccountOpening) codes.Add(ReasonCodes.DeathBeforeAccountOpening);
        // Second guard: today redundant, as Decide already writes this code on the DATE_OF_BIRTH evidence that Against reads.
        if (notesBirth is not null) codes.Add(ReasonCodes.NotesBirthDateConflict);
        codes.AddRange(notesGaps);
        return codes;
    }

    internal static bool NameHolds(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence[EvidenceGroup.Name] is { Status: ComparisonStatus.Exact } or { Status: ComparisonStatus.Partial, Detail: Findings.RomanizationVariant };

    internal static bool NothingAgainst(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        hardConflict is null && !reasonCodes.Contains(ReasonCodes.SourceQualityDowngrade)
        && profile.IsPersonRecord && !profile.Findings.Contains(Findings.ModelRead)
        && !NativeNames.In(evidence[EvidenceGroup.Name])
        && evidence.Values.All(v => v.Status != ComparisonStatus.Conflict && v.Direction != Direction.Conflict);
}
