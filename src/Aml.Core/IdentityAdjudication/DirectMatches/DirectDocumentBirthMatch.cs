using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectDocumentBirthMatch
{
    public const string Reason = ReasonCodes.DirectMatchOnDocumentAndBirth;

    internal static bool Holds(ComparedPair pair) =>
        !pair.Subject.IsEntity && pair.Evidence.IdentificationAgrees() && NameRelates(pair.Evidence.Name)
        && pair.Evidence.DateOfBirth is { Direction: Direction.Support, Status: ComparisonStatus.Exact, Strength: Strength.High }
        && DirectNameBirthMatch.BirthAgrees(pair.Candidate)
        && !pair.Profile.IsSuspect()
        && !pair.BlocksMatch();

    private static bool NameRelates(Evidence name) =>
        name.Status == ComparisonStatus.Exact
        || name.Status == ComparisonStatus.Partial && !name.HasNoCommonScript();

    internal static string IdentificationNote(PartyIdentification d) =>
        DirectMatchWords.DocumentAgrees(d.Type?.Trim(), d.ComparedCountry());
}
