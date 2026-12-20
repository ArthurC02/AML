using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>The score only ranks: never an identity probability, never evidence (docs/decisions.md#identity-and-identification).</summary>
public sealed record RetrievedCandidate(ProfileId ProfileId, ProfileKey ProfileKey, string MatchedName, string Route, double Score, RetrievalMode Mode, bool Truncated = false);
