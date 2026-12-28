using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests;

internal static class TaiwanIds
{
    public static bool IsNationalId(string? n) => IdentificationNumbers.ComparableKey(n, IdentificationType.NationalId) is not null;
}
