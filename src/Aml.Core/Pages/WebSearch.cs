using System.ComponentModel;
using Aml.Core.Shared;

namespace Aml.Core.Pages;

/// <summary>One result of a web search, as the provider ranked it. The title and snippet are the provider's: never evidence,
/// and never read by a model; the snippet is not even kept. <paramref name="Url"/> is null when the provider gave none;
/// <paramref name="Unresolved"/> names why the provider's link gave no real URL (a page problem code), the URL then null.</summary>
public sealed record WebSearchResult(int Rank, string? Url, string? Title, string? Snippet, string? Unresolved = null);

/// <summary>One query's answer: the results, and the provider's search-suggestion block (HTML to be shown with the results)
/// when it gave one.</summary>
public sealed record WebSearchAnswer(IReadOnlyList<WebSearchResult> Results, string? SearchSuggestions = null);

/// <summary>
/// A web search provider (external-sources.md#grounding-search-source-3): a query in, the ranked result list out, never a
/// generated answer. One Infra implementation per provider, chosen by configuration (Search:Provider; Gemini built). The
/// query holds the screened subject's name forms and a fixed keyword list only (system-overview.md#personal-data-boundary).
/// </summary>
public interface IWebSearch
{
    /// <summary>The provider's name, recorded with each search run.</summary>
    string Provider { get; }

    /// <summary>The most results one call asks for: the search engine's first 10.</summary>
    const int MaxCount = 10;

    /// <summary>The longest query a call takes: a built query is a name form of at most 100 characters, quoted, with one fixed
    /// keyword list, well under it.</summary>
    const int MaxQueryLength = 500;

    /// <summary>The first <paramref name="count"/> results for <paramref name="query"/>, each call cut off by the implementation's
    /// own time limit (its settings'). Every implementation first checks its arguments by <see cref="Require"/>, so a caller's
    /// defect is the same in every mode and nothing is sent. A failed or timed-out call throws: <see cref="WebSearchRejectedException"/>
    /// and <see cref="WebSearchProviderFaultException"/> dead-letter the SEARCH_WEB job, anything else is retried as any failed attempt.</summary>
    Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct);

    /// <summary>The port's arguments: a query not blank and at most <see cref="MaxQueryLength"/> characters, a count from 1 to
    /// <see cref="MaxCount"/>; anything else is the caller's defect (<see cref="ArgumentException"/>, never clamped), its message
    /// never holding the query.</summary>
    static void Require(string query, int count)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaxQueryLength)
            throw new ArgumentException($"A web search query must not be blank and must be at most {MaxQueryLength} characters.", nameof(query));
        if (count is < 1 or > MaxCount) throw new ArgumentOutOfRangeException(nameof(count), count, $"A web search asks for 1 to {MaxCount} results.");
    }
}

/// <summary>The provider could not answer now (unreachable, past the time limit, 408, 429, 5xx, an answer cut off, over its size
/// cap or not its JSON, no answer candidate): the SEARCH_WEB job retries it under Batch:MaxAttempts. The message holds the kind
/// of failure and the HTTP status only, never the query, a key or the answer.</summary>
public sealed class WebSearchUnavailableException : Exception
{
    public WebSearchUnavailableException() { }

    public WebSearchUnavailableException(string message) : base(message) { }

    public WebSearchUnavailableException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The provider refused the query itself (a 400 about the request, or the query blocked): the same query meets it
/// again, so the SEARCH_WEB job is dead-lettered, not retried. The message holds the HTTP status or the provider's block reason
/// only.</summary>
public sealed class WebSearchRejectedException : Exception
{
    public WebSearchRejectedException() { }

    public WebSearchRejectedException(string message) : base(message) { }

    public WebSearchRejectedException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The provider refused this host, not the query: its key, model, project or region is wrong (401, 403, 404, another
/// 4xx or a 3xx, a 400 FAILED_PRECONDITION, a key that is no header value). Every query meets it until an operator fixes the
/// provider's settings, so the SEARCH_WEB job is dead-lettered as SEARCH_PROVIDER_FAULT, never blamed on the query. The message
/// holds the HTTP status and the provider's error status only, never a key or a body.</summary>
public sealed class WebSearchProviderFaultException : Exception
{
    public WebSearchProviderFaultException() { }

    public WebSearchProviderFaultException(string message) : base(message) { }

    public WebSearchProviderFaultException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Whether a query built was sent (SENT), or refused and recorded, never rewritten: FORM_REFUSED (its name form holds a
/// search operator, fewer than two letters, or is over 100 characters; it comes first), TOO_MANY_DIGITS (its name form holds four or more digits in total).</summary>
public enum SearchQueryOutcome { Sent, FormRefused, TooManyDigits }

/// <summary>What became of one search result: KEPT (allowed and first of its canonical URL), NOT_ALLOWED (host not on the
/// allowlist), DUPLICATE_URL (an earlier result has the same canonical URL), URL_REFUSED (the URL breaks a page-URL rule),
/// LINK_UNRESOLVED (the provider's link gave no real URL the guard lets through).</summary>
public enum SearchResultOutcome { Kept, NotAllowed, DuplicateUrl, UrlRefused, LinkUnresolved }

/// <summary>QUEUED (its job not yet run), WAITING (searched, waiting for the pages found), COMPLETED, FAILED (its job
/// dead-lettered; a rerun of the batch puts it back to WAITING or QUEUED).</summary>
public enum SearchRunStatus { Queued, Waiting, Completed, Failed }

/// <summary>A fixed keyword list a name form is combined with; <see cref="LegalPersonOnly"/> lists are used for a legal-person subject only.</summary>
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
    [property: Description("KEPT 保留；NOT_ALLOWED 主機不在允許清單；DUPLICATE_URL 與較前的結果正規化網址相同；URL_REFUSED 網址不符網頁網址規則；LINK_UNRESOLVED 搜尋服務的轉址連結未能解析為通過網址檢查的真實網址")] SearchResultOutcome Outcome,
    [property: Description("URL_REFUSED 時不符的規則；LINK_UNRESOLVED 時的網頁問題碼（URL_NOT_ALLOWED、UNREACHABLE、TOO_MANY_REDIRECTS、HTTP_STATUS:<狀態碼>）；其他時省略")] string? Rule = null,
    [property: Description("KEPT 時的網頁編號（正規化網址的 SHA-256）")] string? PageId = null,
    [property: Description("KEPT 時網頁的狀態：PENDING、READ、REFUSED、FAILED")] PageStatus? PageStatus = null,
    [property: Description("網頁判斷的狀態：JUDGED 或 UNANSWERED；主機未設定判斷模型或網頁未讀時省略")] PageJudgmentStatus? JudgmentStatus = null,
    [property: Description("網頁判斷的層級；JUDGED 時才有")] PageTier? Tier = null,
    [property: Description("網頁對案件的用途：PINNED 固定為案件輸入並比對；JUDGED_NOT_NEGATIVE 判斷為非負面，只記錄；PAGE_NOT_READ 網頁 REFUSED 或 FAILED；PAGE_OFF_ALLOWLIST 轉址後的最終網址主機不在允許清單；PAGE_NOT_SETTLED 等待時限到時仍未讀完；網頁尚未讀完且仍在等待時省略")] PageOutcome? Use = null);

/// <summary>One grounding search of a Case's subject (external-sources.md#grounding-search-source-3), stored with the Case:
/// the queries with their outcome, each result with its allowlist outcome and, once settled, its page and what it gave.</summary>
public sealed record SearchRun(
    [property: Description("搜尋編號（隨機）")] string SearchId,
    [property: Description("案件編號")] string CaseId,
    [property: Description("QUEUED 工作未執行；WAITING 已搜尋，等待網頁讀完；COMPLETED 完成；FAILED 工作進入 DEAD_LETTER，problem 為其錯誤碼（批次重跑時回到 WAITING 或 QUEUED）")] SearchRunStatus Status,
    [property: Description("FAILED 時工作的錯誤碼（JOB_ERROR）")] string? Problem,
    [property: Description("SEARCH_WEB 工作")] string JobId,
    [property: Description("工作所屬批次（GET /api/batches/{batchId}）")] string BatchId,
    [property: Description("收到搜尋要求的時間")] DateTimeOffset RequestedAt,
    [property: Description("搜尋服務名稱；搜尋前省略")] string? Provider = null,
    [property: Description("送出查詢的時間；搜尋前省略")] DateTimeOffset? SearchedAt = null,
    [property: Description("完成或失敗的時間")] DateTimeOffset? CompletedAt = null,
    [property: Description("本次搜尋自己寫入的 revision；未寫入（沒有可用網頁，或網頁已在案件輸入中）時省略")] int? Revision = null,
    [property: Description("每個查詢與其結果")] IReadOnlyList<SearchQuery>? Queries = null,
    [property: Description("每筆搜尋結果與其允許清單結果、網頁狀態、網頁判斷層級與用途")] IReadOnlyList<SearchResult>? Results = null);
