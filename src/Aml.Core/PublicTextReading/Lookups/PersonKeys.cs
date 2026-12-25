using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PublicTextReading.Lookups;

public static class PersonKeys
{
    public static IReadOnlyList<string> Of(IEnumerable<string> names) =>
        [.. names.Where(NameComparison.IsName).SelectMany(NameComparison.ExactKeys).Distinct(StringComparer.Ordinal)];
}
