using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Profiles;

// Legacy columns become an ImportedDecision only, never evidence.
public sealed record CandidateRow(string MatchedName, ProfileId ProfileId, string? LegacyReason, bool IsRca, ListFlags? Flags = null, string? LegacyDecision = null);
