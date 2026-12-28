using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record CandidateRow(string MatchedName, ProfileId ProfileId, string? LegacyReason, ListFlags? Flags = null, string? LegacyDecision = null)
{
    public bool IsRca => Flags?.Rca == FlagValue.Yes;
}
