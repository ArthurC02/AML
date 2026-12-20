using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

// Tokens with repeats (term frequency), grams distinct; reading keys are only posted, the reading tier needs no score.
internal sealed record Alias(ProfileKey ProfileKey, string Name, string Key, bool Cjk, int[] TokenIds, int[] GramIds)
{
    public ulong GramSignature { get; } = TermOverlap.Signature(GramIds);
}
