using System.Globalization;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.DirectMatches;

internal static class DirectMatchWords
{
    public static string DocumentAgrees(string? type, CountryCode? country) =>
        $"證件類型 {type}" + (country is { } c ? $"（發證國 {c}）" : " ") + "號碼相符";

    public static string NameStatistics(CountryCode country) => $"依 {country} 姓名統計，";

    public const string NameNotSplit = "姓名無法分出姓與名，無法估計";

    public static string WithLimit(string estimate, int limit) => string.Create(CultureInfo.InvariantCulture, $"{estimate}，上限 {limit:N0}");
}
