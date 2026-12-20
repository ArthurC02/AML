using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

/// <summary>The keys the exact alias and reading tiers post an alias under and look a query up by, the same on both sides.</summary>
internal static class TierKeys
{
    // None for a masked name, which the name comparison never reads.
    public static HashSet<string> Reading(string name) => NameComparison.HasMask(ZeroAsPunctuation(name)) ? [] : NameTerms.ReadingKeys(name);

    public static IEnumerable<string> Exact(string name) => NameComparison.ExactKeys(ZeroAsPunctuation(name));

    // 〇 masks a name character but is also the numeral zero (臺北一〇一): the tiers read it as a character the key drops,
    // so no candidate is lost by it.
    private static string ZeroAsPunctuation(string name) => name.Replace(TextCharacters.IdeographicZero, '-');
}
