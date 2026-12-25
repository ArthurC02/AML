using System.ComponentModel;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.Search;

namespace Aml.Core.Cases;

public sealed record LatestSearch(
    [property: Description("搜尋編號")] SearchId SearchId,
    [property: Description("應讀而未讀取的網頁數；大於 0 時不得視為查無相關網頁")] int DocumentsNotRead);

public static class LatestSearchFile
{
    public const string FileName = "網頁搜尋.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);
}
