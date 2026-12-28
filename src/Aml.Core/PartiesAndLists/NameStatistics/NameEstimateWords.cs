using System.Globalization;

namespace Aml.Core.PartiesAndLists.NameStatistics;

internal static class NameEstimateWords
{
    public static string FullNameListed(string full) => $"全名「{full}」在同性別常見姓名表內";

    public static string Reading(NameEstimate estimate)
    {
        var surname = Holders(estimate.SurnameHolders, estimate.SurnameListed, estimate.SurnameTableRows);
        var given = Holders(estimate.GivenHolders, estimate.GivenListed, estimate.GivenTableRows);
        return string.Create(CultureInfo.InvariantCulture,
            $"讀法 {estimate.Surname}＋{estimate.Given}：姓氏{surname}，名字{given}，估計同名同姓 {estimate.Namesakes:N1} 人");
    }

    private static string Holders(int holders, bool listed, int tableRows) => listed
        ? string.Create(CultureInfo.InvariantCulture, $" {holders:N0} 人")
        : string.Create(CultureInfo.InvariantCulture, $"在前 {tableRows:N0} 名外（以 {holders:N0} 人計）");
}
