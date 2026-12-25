using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectDocumentMatch
{
    public const string Reason = "DIRECT_DOCUMENT_MATCH";

    internal static readonly string[] StrongCounterEvidence =
    [
        ReasonCodes.DeathBeforeAccountOpening, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NewsBirthDateDifference,
        Findings.NotesUnparseable, Findings.NotesTruncated,
        ReasonCodes.NewsGenderDifference, ReasonCodes.AgeDifferenceAtReport,
        ReasonCodes.DobCalendarYearPattern,
    ];

    internal static bool Holds(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        DocumentAgrees(evidence) && NameHolds(evidence) && NothingAgainst(profile, evidence, hardConflict, reasonCodes);

    internal static bool DocumentAgrees(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence.GetValueOrDefault(EvidenceGroup.Document) is { Direction: Direction.Support, Strength: Strength.Unique };

    internal static List<string> Against(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IEnumerable<string> reasonCodes) =>
        [.. reasonCodes.Concat(evidence.Values.Select(v => v.Detail).OfType<string>()).Where(StrongCounterEvidence.Contains).Distinct()];

    internal static bool NameHolds(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence[EvidenceGroup.Name] is { Status: ComparisonStatus.Exact } or { Status: ComparisonStatus.Partial, Detail: Findings.RomanizationVariant };

    internal static bool NothingAgainst(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        hardConflict is null && !reasonCodes.Contains(ReasonCodes.SourceQualityDowngrade)
        && profile.IsPersonRecord && !profile.Findings.Contains(Findings.ModelRead)
        && !NativeNames.In(evidence[EvidenceGroup.Name])
        && evidence.Values.All(v => v.Status != ComparisonStatus.Conflict && v.Direction != Direction.Conflict);
}
