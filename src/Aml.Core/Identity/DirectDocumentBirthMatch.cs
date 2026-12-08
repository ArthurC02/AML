using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Direct document and birth match (identity-adjudication.md#direct-document-and-birth-match): the direct document match with
/// its name condition relaxed. The same unique document and the same full birth date are MATCH although the name is not
/// EXACT, provided the names still relate (<see cref="NameRelates"/>) and every other condition of the direct document match
/// holds. Tried after both direct matches, before stage 3.
/// </summary>
internal static class DirectDocumentBirthMatch
{
    public const string Reason = "DIRECT_DOCUMENT_BIRTH_MATCH";

    /// <summary>
    /// The DOCUMENT evidence is UNIQUE support (<see cref="DirectDocumentMatch.DocumentAgrees"/>); the DATE_OF_BIRTH evidence
    /// is EXACT HIGH support and the birth dates as supplied are one full date on both sides with no birth-date finding
    /// (<see cref="DirectNameBirthMatch.BirthAgrees"/>), not on 1 January; the names relate; the Profile record is not suspect
    /// (<see cref="HardConflictGate.SuspectSourceRecord"/>); nothing stands against the pair
    /// (<see cref="DirectDocumentMatch.NothingAgainst"/>, <see cref="DirectDocumentMatch.Against"/> on <paramref name="recorded"/>).
    /// </summary>
    /// <param name="recorded">The pair's <see cref="DirectDocumentMatch.RecordedWhateverSupport"/>.</param>
    internal static bool Holds(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e,
        IReadOnlyList<string> recorded, DirectNameBirthMatch.SuppliedBirth supplied) =>
        !s.IsEntity && DirectDocumentMatch.DocumentAgrees(e) && NameRelates(e[EvidenceGroup.Name])
        && e.GetValueOrDefault(EvidenceGroup.DateOfBirth) is { Direction: Direction.Support, Status: ComparisonStatus.Exact, Strength: Strength.High }
        && DirectNameBirthMatch.BirthAgrees(s, p, supplied) && !FirstOfJanuary(s.DateOfBirth)
        // Second guard: today redundant, as BirthAgrees requires the one Profile date to equal the customer's, checked just before.
        && !p.DatesOfBirth.Any(d => FirstOfJanuary(d))
        && !HardConflictGate.SuspectSourceRecord(p)
        && DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: [])
        && DirectDocumentMatch.Against(e, recorded).Count == 0;

    // The name is not exact, so the date carries more: a full date on 1 January, the likely placeholder of a year-only
    // value, on either side declines. The direct name and birth match does not read it.
    private static bool FirstOfJanuary(PartialDate? d) => d is { Precision: DatePrecision.Day, Month: 1, Day: 1 };

    /// <summary>
    /// The NAME evidence relates the two: EXACT, or PARTIAL with at least one pair of names in a shared script (any PARTIAL
    /// detail but NOT_COMPARABLE_CROSS_SCRIPT). A name missing on either side does not relate.
    /// </summary>
    internal static bool NameRelates(Evidence name) =>
        name.Status == ComparisonStatus.Exact
        || name.Status == ComparisonStatus.Partial && name.Detail != NameComparison.NotComparableCrossScript;

    /// <summary>The DOCUMENT evidence's note: which document agrees (its type and issuing country; never its number).</summary>
    internal static string DocumentNote(Document d) =>
        $"證件類型 {d.Type?.Trim()}" + (d.ComparedCountry() is { } c ? $"（發證國 {c}）" : " ") + "號碼相符";
}
