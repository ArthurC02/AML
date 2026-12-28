using System.ComponentModel;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Search;

public sealed record WebSearchResult(int Rank, string? Url, string? Title, string? Unresolved = null);

public sealed record WebSearchAnswer(IReadOnlyList<WebSearchResult> Results, string? SearchSuggestions = null);

public interface IWebSearch
{
    string Provider { get; }

    const int MaxCount = 10;

    const int MaxQueryLength = 500;

    Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct);
}

public sealed record FoundResult(int Rank, string? Url, string? Title, string? Unresolved, SearchResultOutcome Outcome, DocumentId? DocumentId = null);

public sealed record GroundingAnswer(IReadOnlyList<FoundResult> Results, IReadOnlyList<string> AllowedHosts, string? SearchSuggestions = null);

public interface IGroundingSearch
{
    string Provider { get; }

    Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct);
}

public class WebSearchUnavailableException : Exception
{
    public WebSearchUnavailableException(string message) : base(message) { }
}

public sealed class WebSearchQuotaSpentException(string message, TimeSpan? retryAfter) : WebSearchUnavailableException(message)
{
    public TimeSpan? RetryAfter => retryAfter;
}

public sealed class WebSearchRejectedException : Exception
{
    public WebSearchRejectedException(string message) : base(message) { }
}

public sealed class WebSearchProviderFaultException : Exception
{
    public WebSearchProviderFaultException(string message) : base(message) { }
}

public enum SearchQueryOutcome { Sent, FormRefused, TooManyDigits, ProviderRefused, ProviderFault, ProviderNotAnswering, PlatformNotAnswering }

public enum SearchResultOutcome { Allowed, NotAllowed, DuplicateUrl, UrlRefused, LinkUnresolved, NotSubmitted }

public enum SearchRunStatus { Queued, Waiting, Completed, Failed }

public sealed record KeywordList(string Name, IReadOnlyList<string> Words, bool LegalPersonOnly = false);

public sealed record SearchQuery(
    [property: Description("送出的查詢：受檢對象的一個姓名寫法加引號，與一組固定關鍵詞")][property: Sensitivity(Sensitivity.Personal)] string Text,
    [property: Description("關鍵詞組：OFFENCES、PROCEDURE、REGULATORY（只用於法人）")] string KeywordList,
    [property: Description("SENT 已送出；FORM_REFUSED 姓名寫法含搜尋運算子、字母少於 2 個或超過 100 字（優先）；TOO_MANY_DIGITS 姓名寫法共含四位以上數字；這兩者拒絕送出，只記錄，不改寫；PROVIDER_REFUSED 搜尋服務拒絕此查詢；PROVIDER_FAULT 搜尋服務拒絕本主機、PROVIDER_NOT_ANSWERING 搜尋服務、PLATFORM_NOT_ANSWERING 公開資料平台，等待時限內都未能回答；SENT 以外都沒有結果，不得視為查無相關網頁")] SearchQueryOutcome Outcome,
    [property: Description("搜尋服務要求與結果一併顯示的搜尋建議區塊（HTML），照原樣保存供顯示；服務未給或查詢未送出時為 null")][property: Sensitivity(Sensitivity.Personal)] string? SearchSuggestions = null);

public sealed record SearchResult(
    [property: Description("第幾個查詢（從 1 起）")] int Query,
    [property: Description("搜尋服務給的名次")] int Rank,
    [property: Description("結果的網址：轉址連結解析後的真實網址，照原樣，最多 2,048 字（更長者為 URL_REFUSED，截斷記錄）；搜尋服務未給網址或 LINK_UNRESOLVED 時為 null")] string? Url,
    [property: Description("搜尋服務給的標題，最多 300 字；不是證據")] string? Title,
    [property: Description("ALLOWED 主機在允許清單，送交讀取；NOT_ALLOWED 主機不在允許清單；DUPLICATE_URL 與較前的結果正規化網址相同；URL_REFUSED 網址不符網頁網址規則；LINK_UNRESOLVED 搜尋服務的轉址連結未能解析為通過網址檢查的真實網址；NOT_SUBMITTED 主機在允許清單，但網頁未能送交讀取，計入 documentsNotRead")] SearchResultOutcome Outcome,
    [property: Description("URL_REFUSED 時不符的規則；LINK_UNRESOLVED 時的網頁問題碼（URL_NOT_ALLOWED、UNREACHABLE、TOO_MANY_REDIRECTS、HTTP_STATUS:<狀態碼>）；其他時省略")] string? Rule = null,
    [property: Description("ALLOWED 時的網頁編號（正規化網址的 SHA-256）")] DocumentId? DocumentId = null,
    [property: Description("ALLOWED 且等待結束後網頁的狀態：PENDING、READ、REFUSED、FAILED；等待中，或網頁已超過暫存時限而不存在時省略")] DocumentStatus? DocumentStatus = null,
    [property: Description("網頁判斷的狀態：ASSESSED 或 UNANSWERED；主機未設定判斷模型或網頁未讀時省略")] PageAssessmentStatus? AssessmentStatus = null,
    [property: Description("網頁判斷的層級；ASSESSED 時才有")] PageTier? Tier = null,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入並比對；ASSESSED_NOT_NEGATIVE 判斷為非負面，只記錄；DOCUMENT_NOT_READ 網頁 REFUSED、FAILED，或已超過暫存時限而不存在（此時無 documentStatus）；PAGE_OFF_ALLOWLIST 轉址後的最終網址主機不在允許清單；DOCUMENT_NOT_SETTLED 等待時限到時仍未讀完；網頁尚未讀完且仍在等待時省略")] DocumentOutcome? Use = null);

public sealed record SearchRun(
    [property: Description("搜尋編號（隨機）")] SearchId SearchId,
    [property: Description("案件編號")] CaseId CaseId,
    [property: Description("QUEUED 工作未執行；WAITING 已搜尋，等待網頁讀完；COMPLETED 完成；FAILED 工作進入 DEAD_LETTER，problem 為其錯誤碼（案件繼續時另開新的搜尋）")] SearchRunStatus Status,
    [property: Description("FAILED 時工作的錯誤碼（JOB_ERROR）")] string? Problem,
    [property: Description("SEARCH_WEB 工作")] JobId JobId,
    [property: Description("收到搜尋要求的時間")] DateTimeOffset RequestedAt,
    [property: Description("搜尋服務名稱；搜尋前省略")] string? Provider = null,
    [property: Description("搜尋完成並將保留的網頁送交讀取的時間，等待網頁的時限由此起算；搜尋前省略")] DateTimeOffset? SearchedAt = null,
    [property: Description("完成或失敗的時間")] DateTimeOffset? CompletedAt = null,
    [property: Description("本次搜尋自己寫入的 revision；未寫入（沒有可用網頁或網頁已在案件輸入中，且未讀取的頁數與案件所載相同）時省略")] int? Revision = null,
    [property: Description("每個查詢與其結果")] IReadOnlyList<SearchQuery>? Queries = null,
    [property: Description("每筆搜尋結果與其允許清單結果、網頁狀態、網頁判斷層級與用途")] IReadOnlyList<SearchResult>? Results = null,
    [property: Description("本次搜尋所用的允許清單（公開資料平台或本主機的 Search:AllowedHosts）；轉址後的最終網址以同一清單判斷；搜尋前省略")] IReadOnlyList<string>? AllowedHosts = null,
    [property: Description("應讀而未讀取的網頁數：DOCUMENT_NOT_READ、DOCUMENT_NOT_SETTLED 與 NOT_SUBMITTED，每頁計一次；大於 0 時不得視為查無相關網頁；完成前省略")] int? DocumentsNotRead = null)
{
    public bool Answered() => Queries?.Any(q => q.Outcome == SearchQueryOutcome.Sent) == true;

    public IReadOnlyList<SearchQueryOutcome>? NotAsked() =>
        (Queries ?? []).Select(q => q.Outcome).Where(o => o != SearchQueryOutcome.Sent).Distinct().Order().ToList() is { Count: > 0 } gaps ? gaps : null;

    public static bool IsGivenUp(SearchQueryOutcome outcome) =>
        outcome is SearchQueryOutcome.ProviderFault or SearchQueryOutcome.ProviderNotAnswering or SearchQueryOutcome.PlatformNotAnswering;

    public SearchQueryOutcome? GivenUpFor() => Queries!.Where(q => IsGivenUp(q.Outcome)).Select(q => (SearchQueryOutcome?)q.Outcome).FirstOrDefault();

    public SearchRun With(SearchQuery query) => this with { Queries = [.. Queries!, query] };
}
