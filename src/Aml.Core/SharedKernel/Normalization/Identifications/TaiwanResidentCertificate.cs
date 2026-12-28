using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.Normalization.Identifications;

internal static partial class TaiwanResidentCertificate
{
    internal static bool IsNumber(string key) => Form().IsMatch(key) && TaiwanNationalId.CheckDigit(WithDigitForSecondLetter(key)) == key[^1];

    private static string WithDigitForSecondLetter(string key) => char.IsAsciiDigit(key[1]) ? key : $"{key[0]}{key[1] - 'A'}{key[2..]}";

    [GeneratedRegex(@"^[A-Z][A-D89][0-9]{8}\z")]
    private static partial Regex Form();
}
