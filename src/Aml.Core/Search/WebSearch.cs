using System.ComponentModel;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Search;

/// <summary>The title and snippet are the provider's: never evidence, never read by a model; the snippet is not even kept.</summary>
public sealed record WebSearchResult(int Rank, string? Url, string? Title, string? Snippet, string? Unresolved = null);

/// <summary>SearchSuggestions: the provider's HTML block to be shown with the results.</summary>
public sealed record WebSearchAnswer(IReadOnlyList<WebSearchResult> Results, string? SearchSuggestions = null);

/// <summary>Never a generated answer; the query holds name forms and fixed keywords only (contexts-and-boundaries.md#personal-data-boundary).</summary>
public interface IWebSearch
{
    string Provider { get; }

    const int MaxCount = 10;

    const int MaxQueryLength = 500;

    /// <summary>Every implementation first calls <see cref="Require"/>, so a caller's defect is the same in every mode.</summary>
    Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct);

    /// <summary>Never clamped; the message never holds the query.</summary>
    static void Require(string query, int count)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaxQueryLength)
            throw new ArgumentException($"A web search query must not be blank and must be at most {MaxQueryLength} characters.", nameof(query));
        if (count is < 1 or > MaxCount) throw new ArgumentOutOfRangeException(nameof(count), count, $"A web search asks for 1 to {MaxCount} results.");
    }
}

/// <summary>One result and what the search made of it; PageId: the page of a KEPT result, submitted for reading already. NOT_SUBMITTED:
/// a page to keep whose submission failed after the provider had answered, a paid answer that must not be lost with it.</summary>
public sealed record FoundResult(int Rank, string? Url, string? Title, string? Unresolved, SearchResultOutcome Outcome, PageId? PageId = null);

/// <param name="AllowedHosts">The allowlist the results were judged by: a page redirected off it is no source either.</param>
public sealed record GroundingAnswer(IReadOnlyList<FoundResult> Results, IReadOnlyList<string> AllowedHosts, string? SearchSuggestions = null);

/// <summary>One call of the Grounding Search (external-sources.md#grounding-search-source-3): the provider asked, its results judged by
/// the allowlist, the pages of the kept ones submitted. Arguments and failures are <see cref="IWebSearch"/>'s.</summary>
public interface IGroundingSearch
{
    string Provider { get; }

    Task<GroundingAnswer> SearchAsync(string query, int count, CancellationToken ct);
}

/// <summary>The provider could not answer now: retried. The message never holds the query, a key or the answer.</summary>
public sealed class WebSearchUnavailableException : Exception
{
    public WebSearchUnavailableException(string message) : base(message) { }
}

/// <summary>The provider refused the query itself: the same query meets it again, so the job is dead-lettered, not retried.</summary>
public sealed class WebSearchRejectedException : Exception
{
    public WebSearchRejectedException(string message) : base(message) { }
}

/// <summary>The provider refused this host's settings, not the query: dead-lettered as SEARCH_PROVIDER_FAULT, never blamed on the query.</summary>
public sealed class WebSearchProviderFaultException : Exception
{
    public WebSearchProviderFaultException(string message) : base(message) { }
}

/// <summary>The search's failure codes, the platform's searchWeb answers among them; listed in the code catalog.</summary>
public static class WebSearchCodes
{
    public const string NotConfigured = "SEARCH_NOT_CONFIGURED";
    public const string Unavailable = "SEARCH_UNAVAILABLE";
    public const string Rejected = "SEARCH_REJECTED";
    public const string ProviderFault = "SEARCH_PROVIDER_FAULT";

    private const string Search = "docs/feature/external-sources.md#grounding-search-source-3";

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) NotConfiguredEntry =
        ("PROBLEM", NotConfigured, "未設定網路搜尋", "此主機沒有設定網路搜尋服務（501）：銀行主機未設定 Search:Provider 也未設定 Platform:Url 時，未排入工作；公開資料平台未設定 Search:Provider 時，searchWeb 以此回應，銀行主機視為平台無法使用（PLATFORM_UNAVAILABLE，依重試預算重試）。", "SearchesEndpoints", Search);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) UnavailableEntry =
        ("PROBLEM", Unavailable, "網路搜尋服務暫時無法使用", "公開資料平台的 searchWeb：其搜尋服務連不上、逾時（Search:TimeoutSeconds）、回應 408、429、5xx、無法歸類的 400，或回應無法讀取（503）；銀行主機的 SEARCH_WEB 工作依重試預算重試（EXCEPTION:WebSearchUnavailableException，與單一應用程式模式相同）。", "SearchesEndpoints", Search);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) RejectedEntry =
        ("PROBLEM", Rejected, "網路搜尋服務拒絕查詢", "公開資料平台的 searchWeb：其搜尋服務拒絕此查詢（未指明本主機原因的 400 INVALID_ARGUMENT、查詢被封鎖；422）；同一查詢再送仍被拒絕，銀行主機的 SEARCH_WEB 工作直接進入 DEAD_LETTER。", "SearchesEndpoints", Search);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) ProviderFaultEntry =
        ("JOB_ERROR", ProviderFault, "搜尋服務拒絕本主機", "SEARCH_WEB 工作：搜尋服務拒絕的是本主機而非查詢（API 金鑰、模型、專案或地區設定錯誤：401、403、404、其他 4xx、3xx、400 FAILED_PRECONDITION、金鑰不是合法標頭值）；每個查詢都會遇到，直接進入 DEAD_LETTER，搜尋紀錄為 FAILED。由維運人員修正本主機的搜尋服務設定（設定 Platform:Url 時為平台上的搜尋服務設定；各設定項目見說明文件）後重跑批次。公開資料平台的 searchWeb 以 424 及此碼回應。", "SearchService.Outcome", "docs/feature/external-sources.md#grounding-search-source-3");

    public static readonly IReadOnlyList<(string Kind, string Code, string Name, string Description, string Rule, string Doc)> All =
        [NotConfiguredEntry, UnavailableEntry, RejectedEntry, ProviderFaultEntry];
}

public enum SearchQueryOutcome { Sent, FormRefused, TooManyDigits }

public enum SearchResultOutcome { Kept, NotAllowed, DuplicateUrl, UrlRefused, LinkUnresolved, NotSubmitted }

public enum SearchRunStatus { Queued, Waiting, Completed, Failed }

public sealed record KeywordList(string Name, IReadOnlyList<string> Words, bool LegalPersonOnly = false);

public sealed record SearchQuery(
    [property: Description("送出的查詢：受檢對象的一個姓名寫法加引號，與一組固定關鍵詞")][property: Sensitivity(Sensitivity.Personal)] string Text,
    [property: Description("關鍵詞組：OFFENCES、PROCEDURE、REGULATORY（只用於法人）")] string KeywordList,
    [property: Description("SENT 已送出；FORM_REFUSED 姓名寫法含搜尋運算子、字母少於 2 個或超過 100 字（優先）；TOO_MANY_DIGITS 姓名寫法共含四位以上數字；後兩者拒絕送出，只記錄，不改寫")] SearchQueryOutcome Outcome,
    [property: Description("搜尋服務要求與結果一併顯示的搜尋建議區塊（HTML），照原樣保存供顯示；服務未給或查詢未送出時為 null")][property: Sensitivity(Sensitivity.Personal)] string? SearchSuggestions = null);

public sealed record SearchResult(
    [property: Description("第幾個查詢（從 1 起）")] int Query,
    [property: Description("搜尋服務給的名次")] int Rank,
    [property: Description("結果的網址：轉址連結解析後的真實網址，照原樣，最多 2,048 字（更長者為 URL_REFUSED，截斷記錄）；搜尋服務未給網址或 LINK_UNRESOLVED 時為 null")] string? Url,
    [property: Description("搜尋服務給的標題，最多 300 字；不是證據")] string? Title,
    [property: Description("KEPT 保留；NOT_ALLOWED 主機不在允許清單；DUPLICATE_URL 與較前的結果正規化網址相同；URL_REFUSED 網址不符網頁網址規則；LINK_UNRESOLVED 搜尋服務的轉址連結未能解析為通過網址檢查的真實網址；NOT_SUBMITTED 應保留，但網頁未能送交讀取，計入 pagesNotRead")] SearchResultOutcome Outcome,
    [property: Description("URL_REFUSED 時不符的規則；LINK_UNRESOLVED 時的網頁問題碼（URL_NOT_ALLOWED、UNREACHABLE、TOO_MANY_REDIRECTS、HTTP_STATUS:<狀態碼>）；其他時省略")] string? Rule = null,
    [property: Description("KEPT 時的網頁編號（正規化網址的 SHA-256）")] PageId? PageId = null,
    [property: Description("KEPT 且等待結束後網頁的狀態：PENDING、READ、REFUSED、FAILED；等待中，或網頁已超過暫存時限而不存在時省略")] PageStatus? PageStatus = null,
    [property: Description("網頁判斷的狀態：JUDGED 或 UNANSWERED；主機未設定判斷模型或網頁未讀時省略")] PageJudgmentStatus? JudgmentStatus = null,
    [property: Description("網頁判斷的層級；JUDGED 時才有")] PageTier? Tier = null,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入並比對；JUDGED_NOT_NEGATIVE 判斷為非負面，只記錄；PAGE_NOT_READ 網頁 REFUSED、FAILED，或已超過暫存時限而不存在（此時無 pageStatus）；PAGE_OFF_ALLOWLIST 轉址後的最終網址主機不在允許清單；PAGE_NOT_SETTLED 等待時限到時仍未讀完；網頁尚未讀完且仍在等待時省略")] PageOutcome? Use = null);

public sealed record SearchRun(
    [property: Description("搜尋編號（隨機）")] SearchId SearchId,
    [property: Description("案件編號")] CaseId CaseId,
    [property: Description("QUEUED 工作未執行；WAITING 已搜尋，等待網頁讀完；COMPLETED 完成；FAILED 工作進入 DEAD_LETTER，problem 為其錯誤碼（批次重跑時回到 WAITING 或 QUEUED）")] SearchRunStatus Status,
    [property: Description("FAILED 時工作的錯誤碼（JOB_ERROR）")] string? Problem,
    [property: Description("SEARCH_WEB 工作")] JobId JobId,
    [property: Description("工作所屬批次（GET /api/v1/batches/{batchId}）")] BatchId BatchId,
    [property: Description("收到搜尋要求的時間")] DateTimeOffset RequestedAt,
    [property: Description("搜尋服務名稱；搜尋前省略")] string? Provider = null,
    [property: Description("搜尋完成並將保留的網頁送交讀取的時間，等待網頁的時限由此起算；搜尋前省略")] DateTimeOffset? SearchedAt = null,
    [property: Description("完成或失敗的時間")] DateTimeOffset? CompletedAt = null,
    [property: Description("本次搜尋自己寫入的 revision；未寫入（沒有可用網頁或網頁已在案件輸入中，且未讀取的頁數與案件所載相同）時省略")] int? Revision = null,
    [property: Description("每個查詢與其結果")] IReadOnlyList<SearchQuery>? Queries = null,
    [property: Description("每筆搜尋結果與其允許清單結果、網頁狀態、網頁判斷層級與用途")] IReadOnlyList<SearchResult>? Results = null,
    [property: Description("本次搜尋所用的允許清單（公開資料平台或本主機的 Search:AllowedHosts）；轉址後的最終網址以同一清單判斷；搜尋前省略")] IReadOnlyList<string>? AllowedHosts = null,
    [property: Description("應讀而未讀取的網頁數：PAGE_NOT_READ、PAGE_NOT_SETTLED 與 NOT_SUBMITTED，每頁計一次；大於 0 時不得視為查無相關網頁；完成前省略")] int? PagesNotRead = null);
