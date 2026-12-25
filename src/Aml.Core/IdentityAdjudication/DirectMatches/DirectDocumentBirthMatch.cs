using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

/// <summary>docs/domain/identity-rules.md#direct-document-and-birth-match. Tried after both direct matches, before stage 3.</summary>
internal static class DirectDocumentBirthMatch
{
    public const string Reason = "DIRECT_DOCUMENT_BIRTH_MATCH";

    internal static bool Holds(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e,
        IReadOnlyList<string> recorded, SuppliedBirth supplied) =>
        !s.IsEntity && DirectDocumentMatch.DocumentAgrees(e) && NameRelates(e[EvidenceGroup.Name])
        && e.GetValueOrDefault(EvidenceGroup.DateOfBirth) is { Direction: Direction.Support, Status: ComparisonStatus.Exact, Strength: Strength.High }
        && DirectNameBirthMatch.BirthAgrees(s, p, supplied)
        && !HardConflictGate.SuspectSourceRecord(p)
        && DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, reasonCodes: [])
        && DirectDocumentMatch.Against(e, recorded).Count == 0;

    internal static bool NameRelates(Evidence name) =>
        name.Status == ComparisonStatus.Exact
        || name.Status == ComparisonStatus.Partial && name.Detail != NameComparison.NotComparableCrossScript;

    /// <summary>Never the document number.</summary>
    internal static string DocumentNote(Document d) =>
        DirectMatchWords.DocumentAgrees(d.Type?.Trim(), d.ComparedCountry());
}
