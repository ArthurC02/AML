using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PublicTextReading.Lookups;

/// <summary>What a lookup finds a person by, the same for the unmasked names of a page's person and for the customer's: two share
/// one exactly where the bank's name comparison is EXACT, the only page persons it makes candidates.</summary>
public static class PersonKeys
{
    public static IReadOnlyList<string> Of(IEnumerable<string> names) =>
        [.. names.Where(NameComparison.IsName).SelectMany(NameComparison.ExactKeys).Distinct(StringComparer.Ordinal)];
}
