using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal sealed record AliasTerms(ProfileKey ProfileKey, string Name, bool Cjk, string[] Tokens, string[] Grams, string[] ReadingKeys, string[] ExactKeys)
{
    public static AliasTerms[] Of(IEnumerable<SourceProfile> profiles) =>
        profiles
            .SelectMany(p => p.Names.Distinct().Select(name => (p.ProfileKey, Name: name)))
            .AsParallel().AsOrdered()
            .Select(x => Of(x.ProfileKey, x.Name))
            .OfType<AliasTerms>()
            .ToArray();

    private static AliasTerms? Of(ProfileKey profileKey, string name)
    {
        var key = NameComparison.NameKey(name, foldVariants: true);
        var punctuationOnly = key.Length == 0 || !NameComparison.IsName(name);
        return punctuationOnly ? null
            : new AliasTerms(profileKey, name, NameTerms.IsCjk(key), NameTerms.Tokens(name), [.. NameTerms.Grams(key)], [.. TierKeys.Reading(name)],
                [.. TierKeys.Exact(name).Distinct(StringComparer.Ordinal)]);
    }
}
