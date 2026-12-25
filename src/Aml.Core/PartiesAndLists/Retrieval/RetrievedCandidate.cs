using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record RetrievedCandidate(ProfileId ProfileId, ProfileKey ProfileKey, string MatchedName, string Route, double Score, RetrievalMode Mode, bool Truncated = false);
