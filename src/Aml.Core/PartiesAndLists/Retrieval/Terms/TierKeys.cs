using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal static class TierKeys
{
    public static HashSet<string> Reading(string name) =>
        NameComparison.HasMask(ZeroAsPunctuation(name)) ? [] : Romanization.ReadingKeys(name).ToHashSet(StringComparer.Ordinal);

    public static IEnumerable<string> Exact(string name) => NameComparison.ExactKeys(ZeroAsPunctuation(name));

    private static string ZeroAsPunctuation(string name) => name.Replace(TextCharacters.IdeographicZero, '-');
}
