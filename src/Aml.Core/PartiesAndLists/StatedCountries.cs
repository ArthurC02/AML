using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists;

internal sealed record StatedCountries(IReadOnlyList<string> Values, IReadOnlyList<Finding> Findings, string Field)
{
    internal HashSet<CountryCode> Codes => [.. Values.SelectMany(SourceValues.TypedCountries)];

    internal bool ReadWhole => Values.All(IsReadAsCountries) && !Findings.Any(f => f.Is(SharedKernel.Findings.Ambiguous, Field));

    private static bool IsReadAsCountries(string value) =>
        SourceValues.NullIfPlaceholder(value) is null || SourceValues.TypedCountries(value).Count > 0 && (CountryCode.Of(value.Trim()) is not null || !SourceValues.CountryValues(value).Ambiguous);
}
