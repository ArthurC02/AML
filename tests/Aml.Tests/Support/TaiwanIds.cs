using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests;

internal static class TaiwanIds
{
    /// <summary>The number's key has the form of a Taiwan national ID (a letter, gender digit 1 or 2, seven digits) and its
    /// check digit, as the product compares it (<see cref="DocumentNumbers.ComparableKey"/>). The check digit catches most
    /// typing errors, but some substitutions and swaps pass.</summary>
    public static bool IsNationalId(string? n) => DocumentNumbers.ComparableKey(n, DocumentType.NationalId) is not null;
}
