using Aml.Core.SharedKernel;

namespace Aml.Tests;

internal static class Found
{
    public static IReadOnlyList<Finding> Of(params IEnumerable<string> written) => [.. written.Select(Finding.Parse)];

    public static List<string> Written(this IEnumerable<Finding> findings) => [.. findings.Select(f => f.ToString())];
}
