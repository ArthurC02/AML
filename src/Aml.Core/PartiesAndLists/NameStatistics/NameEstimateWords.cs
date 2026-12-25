using System.Globalization;

namespace Aml.Core.PartiesAndLists.NameStatistics;

internal static class NameEstimateWords
{
    public static string FullNameListed(string full) => $"全名「{full}」在同性別常見姓名表內";

    public static string Reading(NameEstimate e) => string.Create(CultureInfo.InvariantCulture,
        $"讀法 {e.Surname}＋{e.Given}：姓氏{Holders(e.SurnameHolders, e.SurnameListed, e.SurnameTableRows)}，名字{Holders(e.GivenHolders, e.GivenListed, e.GivenTableRows)}，估計同名同姓 {e.Namesakes:N1} 人");

    private static string Holders(int holders, bool listed, int tableRows) => listed
        ? string.Create(CultureInfo.InvariantCulture, $" {holders:N0} 人")
        : string.Create(CultureInfo.InvariantCulture, $"在前 {tableRows:N0} 名外（以 {holders:N0} 人計）");
}
