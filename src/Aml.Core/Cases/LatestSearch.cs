using System.ComponentModel;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases;

public sealed record LatestSearch(
    [property: Description("搜尋編號")] SearchId SearchId,
    [property: Description("應讀而未讀取的網頁數；大於 0 時不得視為查無相關網頁")] int DocumentsNotRead,
    [property: Description("未得到回答的查詢的原因（SEARCH_QUERY_OUTCOME，SENT 以外），每項一次；有任何一項時不得視為查無相關網頁；每個查詢都得到回答時省略")] IReadOnlyList<SearchQueryOutcome>? NotAsked = null)
{
    public IReadOnlyList<string> NotChecked() =>
        [.. (NotAsked ?? []).Select(EnumCodes.Code), .. DocumentsNotRead > 0 ? [EnumCodes.Code(DocumentOutcome.DocumentNotRead)] : (string[])[]];

    public bool MayFindMore() => DocumentsNotRead > 0 || (NotAsked ?? []).Any(SearchRun.IsGivenUp);

    public bool StillHoldsAfter(LatestSearch later) => NotChecked().SequenceEqual(later.NotChecked()) && DocumentsNotRead == later.DocumentsNotRead;
}
