using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

/// <summary>One indexed name of a Profile and every term the routes post it under.</summary>
internal sealed record AliasTerms(ProfileKey ProfileKey, string Name, string Key, bool Cjk, string[] Tokens, string[] Grams, string[] ReadingKeys, string[] ExactKeys)
{
    /// <summary>In Profile order, each Profile's distinct names in order; a name that is no name is left out.</summary>
    public static AliasTerms[] Of(IEnumerable<SourceProfile> profiles) =>
        profiles
            .SelectMany(p => p.Names.Distinct().Select(name => (p.ProfileKey, Name: name)))
            .AsParallel().AsOrdered()
            .Select(x => Of(x.ProfileKey, x.Name))
            .OfType<AliasTerms>()
            .ToArray();

    private static AliasTerms? Of(ProfileKey profileKey, string name)
    {
        var key = NameTerms.Key(name);
        var punctuationOnly = key.Length == 0 || !NameComparison.IsName(name);
        return punctuationOnly ? null
            : new AliasTerms(profileKey, name, key, NameTerms.IsCjk(key), NameTerms.Tokens(name), [.. NameTerms.Grams(key)], [.. TierKeys.Reading(name)],
                [.. TierKeys.Exact(name).Distinct(StringComparer.Ordinal)]);
    }
}
