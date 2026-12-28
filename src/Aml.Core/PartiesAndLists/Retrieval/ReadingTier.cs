using Aml.Core.PartiesAndLists.Retrieval.Aliases;
using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval;

internal sealed class ReadingTier(TermPostings readings, AliasProfiles aliasProfiles)
{
    public int[] Aliases(IEnumerable<string> names, HashSet<int> excluded, bool confirm)
    {
        var found = new HashSet<int>();
        var hits = names.SelectMany(name => readings.AliasesWithAny(TierKeys.Reading(name)), (name, at) => (Name: name, At: at));
        var admitted = hits.Where(h => !found.Contains(h.At) && !excluded.Contains(aliasProfiles.ProfileOf(h.At))
            && (!confirm || Confirms(h.Name, aliasProfiles.Aliases[h.At])));
        foreach (var hit in admitted) found.Add(hit.At);
        return [.. found];
    }

    private static bool Confirms(string name, Alias alias) =>
        (alias.Cjk && NameTerms.IsCjk(NameComparison.NameKey(name, foldVariants: true))) || ComparisonAccepts(name, alias.Name);

    private static bool ComparisonAccepts(string name, string alias) => NameComparison.CompareNames([name], [alias]) switch
    {
        (ComparisonStatus.Exact, _) => true,
        (ComparisonStatus.Partial, EvidenceDetails.NotComparableCrossScript or Findings.RomanizationVariant) => true,
        _ => false,
    };
}
