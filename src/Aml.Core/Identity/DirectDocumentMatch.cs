using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

internal static class DirectDocumentMatch
{
    public const string Reason = "DIRECT_DOCUMENT_MATCH";
    public const string ModelReadProfile = "MODEL_READ";

    /// <summary>
    /// Strong evidence against the pair that the rules record without a conflict status or let yield to a unique
    /// identifier: on the pair's reason codes or an evidence group's detail, it blocks the direct match.
    /// </summary>
    internal static readonly string[] StrongCounterEvidence =
    [
        ReasonCodes.DeathBeforeAccountOpening, ReasonCodes.NotesBirthDateConflict, ReasonCodes.NewsBirthDateDifference,
        ReasonCodes.NewsGenderDifference, ReasonCodes.AgeDifferenceAtReport,
        // A full birth date 11 years off on the same day is uncertain, not agreement: a recycled number's only brake (user, 2026-12-03).
        ReasonCodes.DobCalendarYearPattern,
    ];

    public static bool Matches(ScreenedSubject subject, SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        Holds(subject, profile, evidence, hardConflict, reasonCodes) && Against(evidence, reasonCodes).Count == 0;

    /// <summary>The measured B′ condition (with the number, type and country it requires stated), before strong counter-evidence.</summary>
    internal static bool Holds(ScreenedSubject subject, SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        subject.Document is { } doc && (profile.Documents ?? []).Any(d => Agrees(doc, d))
        && NameHolds(evidence) && NothingAgainst(profile, evidence, hardConflict, reasonCodes);

    /// <summary>The strong counter-evidence codes on the reason codes or the evidence details, each once.</summary>
    internal static List<string> Against(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IEnumerable<string> reasonCodes) =>
        [.. reasonCodes.Concat(evidence.Values.Select(v => v.Detail).OfType<string>()).Where(StrongCounterEvidence.Contains).Distinct()];

    /// <summary>
    /// DEATH_BEFORE_ACCOUNT_OPENING and NOTES_BIRTH_DATE_CONFLICT as their rules read them whatever support agrees (the
    /// rules record them only without HIGH or UNIQUE support); the caller has found no gate rule for the pair.
    /// </summary>
    internal static List<string> RecordedWhateverSupport(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e,
        IReadOnlyList<NewsItem> news, PairTexts texts)
    {
        var codes = new List<string>();
        if (HardConflictGate.DeathBeforeAccountOpening(s, p, e, whateverSupport: true)) codes.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (HardConflictGate.StatedBirthInNotes(s, p, e, news, texts, whateverSupport: true) is not null) codes.Add(ReasonCodes.NotesBirthDateConflict);
        return codes;
    }

    private static bool Agrees(Document s, Document p) =>
        DocumentNumbers.SameKind(s, p, person: true)
        && DocumentNumbers.ComparableNumber(s, person: true) is { } key
        && key == DocumentNumbers.ComparableNumber(p, person: true);

    internal static bool NameHolds(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence) =>
        evidence[EvidenceGroup.Name] is { Status: ComparisonStatus.Exact } or { Status: ComparisonStatus.Partial, Detail: Findings.RomanizationVariant };

    internal static bool NothingAgainst(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        string? hardConflict, IReadOnlyList<string> reasonCodes) =>
        hardConflict is null && !reasonCodes.Contains(ReasonCodes.SourceQualityDowngrade)
        && IdentityDecisionPolicy.IsPersonRecord(profile) && !profile.Findings.Contains(ModelReadProfile)
        && !NativeNames.In(evidence[EvidenceGroup.Name])
        && evidence.Values.All(v => v.Status != ComparisonStatus.Conflict && v.Direction != Direction.Conflict);
}
