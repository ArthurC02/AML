using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

internal sealed record Alias(ProfileKey ProfileKey, string Name, string Key, bool Cjk, int[] TokenIds, int[] GramIds)
{
    public TermSet Grams { get; } = new(GramIds.Length, TermOverlap.Signature(GramIds));
}
