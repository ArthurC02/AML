using System.Collections.Frozen;
using Aml.Core.PartiesAndLists.Retrieval.Terms;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>The aliases sharing a key under which the name comparison rates the pair EXACT (identity-adjudication.md#retrieval-modes).</summary>
internal sealed class ExactAliasTier
{
    private readonly FrozenDictionary<string, int[]> _aliasPositionsByKey;

    public ExactAliasTier(AliasTerms[] terms) =>
        _aliasPositionsByKey = terms.SelectMany((t, at) => t.ExactKeys.Select(key => (Key: key, At: at)))
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .ToFrozenDictionary(g => g.Key, g => g.Select(x => x.At).ToArray(), StringComparer.Ordinal);

    public int[] Aliases(IEnumerable<string> queries) =>
        queries.SelectMany(TierKeys.Exact).Distinct(StringComparer.Ordinal)
            .SelectMany(k => _aliasPositionsByKey.GetValueOrDefault(k) ?? []).Distinct().ToArray();
}
