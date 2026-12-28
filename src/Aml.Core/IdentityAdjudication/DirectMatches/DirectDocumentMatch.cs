using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectDocumentMatch
{
    public const string Reason = ReasonCodes.DirectMatchOnDocument;

    internal static bool Holds(ComparedPair pair) => Identifies(pair) && !pair.BlocksMatch();

    internal static List<string> HeldBackBy(ComparedPair pair) => Identifies(pair) && pair.NothingConflicts() ? pair.CounterEvidence() : [];

    private static bool Identifies(ComparedPair pair) =>
        !pair.Subject.IsEntity && pair.Evidence.IdentificationAgrees() && NameHolds(pair.Evidence.Name);

    private static bool NameHolds(Evidence name) =>
        name.Status == ComparisonStatus.Exact || name.Status == ComparisonStatus.Partial && name.AgreesByReadingOnly();
}
