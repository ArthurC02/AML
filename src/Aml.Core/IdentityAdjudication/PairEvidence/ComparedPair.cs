using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record ComparedPair(CandidatePair Candidate, ComparedEvidence Evidence, IReadOnlyList<string> NotesGaps)
{
    private static readonly string[] CounterEvidenceCodes =
    [
        ReasonCodes.DeathBeforeAccountOpening, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NewsBirthDateDifference,
        Findings.NotesUnparseable, Findings.NotesTruncated,
        ReasonCodes.NewsGenderDifference, ReasonCodes.AgeDifferenceAtReport,
        ReasonCodes.DobCalendarYearPattern,
    ];

    internal ScreenedSubject Subject => Candidate.Subject;

    internal SourceProfile Profile => Candidate.Profile;

    internal static ComparedPair Of(CandidatePair candidate) => new(candidate, EvidenceBuilder.Build(candidate), candidate.NotesGaps());

    internal bool BlocksMatch() =>
        !NothingConflicts() || CounterEvidence().Count > 0 || Evidence.Document.IsUnsettled() || Profile.DeceasedFlagContradictsDate();

    internal bool NothingConflicts() =>
        Profile.IsPersonRecord && !Profile.Findings.Contains(Finding.ModelRead) && !Evidence.HasAnyConflict();

    internal List<string> CounterEvidence()
    {
        List<string> recorded = Candidate.Kept.DiedBeforeAccountOpening() ? [ReasonCodes.DeathBeforeAccountOpening, .. NotesGaps] : [.. NotesGaps];
        return [.. recorded.Concat(Evidence.Values.Select(v => v.Detail).OfType<string>()).Where(CounterEvidenceCodes.Contains).Distinct()];
    }

    internal IReadOnlyList<EvidenceGroup>? MissingKeyFields()
    {
        (EvidenceGroup Group, bool OnRecord)[] fields =
            [
                (EvidenceGroup.DateOfBirth, Profile.DatesOfBirth.Count > 0),
                (EvidenceGroup.IdentityDocument, Profile.Identifications?.Any(d => d.ComparableNumber(person: true) is not null) == true),
                (EvidenceGroup.Gender, Profile.Gender is not null),
                (EvidenceGroup.Nationality, Profile.StatedCitizenship.Codes.Count > 0),
            ];
        List<EvidenceGroup> missing = [.. fields.Where(f => f.OnRecord && Evidence[f.Group].Status == ComparisonStatus.SubjectMissing).Select(f => f.Group)];
        return missing.Count == 0 ? null : missing;
    }

    internal ComparedPair WithNotesBirth()
    {
        if (NotesBirth() is not { } born) return this;
        var note = EvidenceNoteWords.NotesBirth(born, Subject.DateOfBirth);
        return this with { Evidence = Evidence.With(Evidence[EvidenceGroup.DateOfBirth] with { Detail = ReasonCodes.NotesBirthDateConflict, Note = note }) };
    }

    private NotesEvents.Event? NotesBirth()
    {
        if (Subject.DateOfBirth is not { } born || Profile.DatesOfBirth.Count > 0 || Profile.Notes is null || AStatedValueAgrees()) return null;
        if (Candidate.Texts.Notes is not { PersonBirths.Count: > 0, StatesAge: false } notes
            || notes.Years.Any(y => Math.Abs(y - born.Year) <= IdentityParameters.DobToleranceYears)) return null;
        bool Far(PartialDate d) => born.IsMoreThanYearsApart(d, IdentityParameters.DobToleranceYears);
        return notes.BirthDates.All(Far) && notes.PersonBirths.All(b => Far(b.On)) ? notes.PersonBirths[0] : null;
    }

    private bool AStatedValueAgrees() =>
        Evidence.Values.Any(v => v.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate && v.Status is ComparisonStatus.Exact or ComparisonStatus.Partial
            && v.Detail != ReasonCodes.StatedBirthDateWithinTolerance);
}
