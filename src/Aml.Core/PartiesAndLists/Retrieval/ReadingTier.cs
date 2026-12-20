using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>The aliases sharing a whole-name reading key with a query (identity-adjudication.md#retrieval-modes).</summary>
internal sealed class ReadingTier(TermPostings readings, Alias[] aliases, AliasProfiles aliasProfiles)
{
    // With confirm, a Latin pair the name comparison rejects is dropped; a Han pair is kept for recall (a homophone written
    // for the right character).
    public int[] Aliases(IEnumerable<string> names, HashSet<int> excluded, bool confirm)
    {
        var found = new HashSet<int>();
        var hits = names.SelectMany(name => readings.AliasesWithAny(TierKeys.Reading(name)), (name, at) => (Name: name, At: at));
        foreach (var hit in hits.Where(h => !found.Contains(h.At) && Admits(h.Name, h.At, excluded, confirm))) found.Add(hit.At);
        return [.. found];
    }

    private bool Admits(string name, int at, HashSet<int> excluded, bool confirm) =>
        !excluded.Contains(aliasProfiles.ProfileOf(at)) && (!confirm || Confirms(name, aliases[at]));

    private static bool Confirms(string name, Alias alias) =>
        (alias.Cjk && NameTerms.IsCjk(NameTerms.Key(name))) || ComparisonAccepts(name, alias.Name);

    private static bool ComparisonAccepts(string name, string alias) => NameComparison.CompareNames([name], [alias]) switch
    {
        (ComparisonStatus.Exact, _) => true,
        (ComparisonStatus.Partial, NameComparison.NotComparableCrossScript or Findings.RomanizationVariant) => true,
        _ => false,
    };
}
