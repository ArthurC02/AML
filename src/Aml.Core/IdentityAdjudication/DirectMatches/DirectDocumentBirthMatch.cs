using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectDocumentBirthMatch
{
    public const string Reason = ReasonCodes.DirectMatchOnDocumentAndBirth;

    internal static bool Holds(RealDates.Pair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, IReadOnlyList<string> recorded) =>
        !pair.Subject.IsEntity && DirectDocumentMatch.DocumentAgrees(e) && NameRelates(e[EvidenceGroup.Name])
        && e.GetValueOrDefault(EvidenceGroup.DateOfBirth) is { Direction: Direction.Support, Status: ComparisonStatus.Exact, Strength: Strength.High }
        && DirectNameBirthMatch.BirthAgrees(pair)
        && !HardConflictGate.SuspectSourceRecord(pair.Profile)
        && DirectDocumentMatch.NothingAgainst(pair.Profile, e, reasonCodes: [])
        && DirectDocumentMatch.Against(e, recorded).Count == 0;

    internal static bool NameRelates(Evidence name) =>
        name.Status == ComparisonStatus.Exact
        || name.Status == ComparisonStatus.Partial && !name.HasNoCommonScript();

    internal static string IdentificationNote(PartyIdentification d) =>
        DirectMatchWords.DocumentAgrees(d.Type?.Trim(), d.ComparedCountry());
}
