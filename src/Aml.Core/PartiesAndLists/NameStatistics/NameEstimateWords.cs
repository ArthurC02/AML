using System.Globalization;

namespace Aml.Core.PartiesAndLists.NameStatistics;

internal static class NameEstimateWords
{
    public static string FullNameListed(string full) => $"全名「{full}」在同性別常見姓名表內";

    public static string Reading(string surname, string given, string surnameHolders, string givenHolders, double namesakes) =>
        string.Create(CultureInfo.InvariantCulture, $"讀法 {surname}＋{given}：姓氏{surnameHolders}，名字{givenHolders}，估計同名同姓 {namesakes:N1} 人");

    public static string Listed(string count) => $" {count} 人";

    public static string BeyondTable(int rows, string count) => string.Create(CultureInfo.InvariantCulture, $"在前 {rows:N0} 名外（以 {count} 人計）");
}
