using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests;

internal static class TaiwanIds
{
    public static bool IsNationalId(string? n) => DocumentNumbers.ComparableKey(n, DocumentType.NationalId) is not null;
}
