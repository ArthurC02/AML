using System.Collections.Frozen;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal sealed class TermPostings
{
    private readonly FrozenDictionary<string, int> _ids;
    private readonly int[][] _aliasesWith;

    public TermPostings(IReadOnlyList<string[]> termsPerAlias, out int[][] idsPerAlias)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var aliasesWith = new List<List<int>>();
        idsPerAlias = new int[termsPerAlias.Count][];
        for (var alias = 0; alias < termsPerAlias.Count; alias++) idsPerAlias[alias] = Array.ConvertAll(termsPerAlias[alias], term => Post(term, alias));
        _ids = ids.ToFrozenDictionary(StringComparer.Ordinal);
        _aliasesWith = [.. aliasesWith.Select(a => a.ToArray())];

        int Post(string term, int alias)
        {
            if (!ids.TryGetValue(term, out var id))
            {
                ids[term] = id = ids.Count;
                aliasesWith.Add([]);
            }
            var posted = aliasesWith[id];
            if (posted.Count == 0 || posted[^1] != alias) posted.Add(alias);
            return id;
        }
    }

    public int TermCount => _aliasesWith.Length;

    public int[] KnownIds(IEnumerable<string> terms) => [.. terms.Select(t => _ids.GetValueOrDefault(t, -1)).Where(id => id >= 0)];

    public ReadOnlySpan<int> AliasesWith(int id) => _aliasesWith[id];

    public IEnumerable<int> AliasesWithAny(IEnumerable<string> terms) => KnownIds(terms).SelectMany(id => _aliasesWith[id]);

    public int DocumentFrequency(int id) => _aliasesWith[id].Length;
}
