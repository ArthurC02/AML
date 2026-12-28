using Aml.Core.SharedKernel.Codes;

namespace Aml.Core.Search;

public static class WebSearchCodes
{
    public const string NotConfigured = "SEARCH_NOT_CONFIGURED";
    public const string Unavailable = "SEARCH_UNAVAILABLE";
    public const string QuotaSpent = "SEARCH_QUOTA_SPENT";
    public const string Rejected = "SEARCH_REJECTED";
    public const string ProviderFault = "SEARCH_PROVIDER_FAULT";

    private const string Sources = "docs/feature/external-sources.md";
    private const string Screening = "docs/domain/screening-and-sources.md";

    private static readonly Dictionary<Type, string> Kinds = new()
    {
        [typeof(SearchQueryOutcome)] = "SEARCH_QUERY_OUTCOME",
        [typeof(SearchResultOutcome)] = "SEARCH_RESULT_OUTCOME",
        [typeof(DocumentOutcome)] = "DOCUMENT_OUTCOME",
        [typeof(SearchRunStatus)] = "SEARCH_RUN_STATUS",
    };

    public static readonly CodeTable Table = new(Kinds,
    [
        ("PROBLEM", NotConfigured, "未設定網路搜尋", "此主機沒有設定網路搜尋服務（501）：公開資料平台未設定 Search:Provider 時，searchWeb 以此回應，銀行主機視為平台無法使用（PLATFORM_UNAVAILABLE）。", "SearchesEndpoints", Sources + "#grounding-search-source-3"),
        ("PROBLEM", Unavailable, "網路搜尋服務暫時無法使用", "公開資料平台的 searchWeb：其搜尋服務連不上、逾時（Search:TimeoutSeconds）、回應 408、5xx、無法歸類的 400，或回應無法讀取（503）；銀行主機的 SEARCH_WEB 工作延後（EXCEPTION:WebSearchUnavailableException，與單一應用程式模式相同），等待時限到時記為 PROVIDER_NOT_ANSWERING。", "SearchesEndpoints", Sources + "#grounding-search-source-3"),
        ("PROBLEM", QuotaSpent, "網路搜尋服務配額用盡", "公開資料平台的 searchWeb：其搜尋服務以 429 回應，用盡的是搜尋服務給平台的配額，不是呼叫端的配額（429；搜尋服務告知時附 Retry-After 秒數）；銀行主機的 SEARCH_WEB 工作延後，不早於該時間（EXCEPTION:WebSearchQuotaSpentException），不計入嘗試，等待時限到時記為 PROVIDER_NOT_ANSWERING。", "SearchesEndpoints", Sources + "#grounding-search-source-3"),
        ("PROBLEM", Rejected, "網路搜尋服務拒絕查詢", "公開資料平台的 searchWeb：其搜尋服務拒絕此查詢（未指明本主機原因的 400 INVALID_ARGUMENT、查詢被封鎖；422）；同一查詢再送仍被拒絕，銀行主機的 SEARCH_WEB 工作將此查詢記為 PROVIDER_REFUSED，其他查詢照常送出。", "SearchesEndpoints", Sources + "#grounding-search-source-3"),
        ("JOB_ERROR", ProviderFault, "搜尋服務拒絕本主機", "SEARCH_WEB 工作：搜尋服務拒絕的是本主機而非查詢（API 金鑰、模型、專案或地區設定錯誤：401、403、404、其他 4xx、3xx、400 FAILED_PRECONDITION）；每個查詢都會遇到，工作延後至等待時限（CaseWorkflow:MaxWaitHours），由維運人員在時限內修正本主機的搜尋服務設定（設定 Platform:Url 時為平台上的搜尋服務設定；各設定項目見說明文件）；時限到時記為 PROVIDER_FAULT，案件繼續。公開資料平台的 searchWeb 以 424 及此碼回應。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "SENT", "已送出", "查詢已送給搜尋服務。", "SearchQueries.Build", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "PROVIDER_REFUSED", "搜尋服務拒絕此查詢", "搜尋服務拒絕了這個查詢，再送仍會被拒絕；其他查詢照常送出。沒有結果，不得視為查無相關網頁。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "PROVIDER_FAULT", "搜尋服務拒絕本主機", "搜尋服務拒絕本主機的設定，等待時限（CaseWorkflow:MaxWaitHours）或最後一次嘗試時仍未修正；此查詢未得到回答，不得視為查無相關網頁。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "PROVIDER_NOT_ANSWERING", "搜尋服務未回應", "搜尋服務在等待時限（CaseWorkflow:MaxWaitHours）或最後一次嘗試時仍無法使用；此查詢未得到回答，不得視為查無相關網頁。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "PLATFORM_NOT_ANSWERING", "公開資料平台未回應", "公開資料平台在等待時限（CaseWorkflow:MaxWaitHours）或最後一次嘗試時仍無法使用；此查詢未得到回答，不得視為查無相關網頁。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "FORM_REFUSED", "姓名寫法不能送出", "清理後的姓名寫法含搜尋運算子（OR、AND、以減號開頭的詞、詞首去掉非字母字元後的 site:、inurl:、intitle:、filetype:、括號）、字母少於 2 個或超過 100 字（優先於 TOO_MANY_DIGITS）；不送出，只記錄；不改寫，也不以其他查詢遞補。", "SearchQueries.Build", Sources + "#grounding-search-source-3"),
        ("SEARCH_QUERY_OUTCOME", "TOO_MANY_DIGITS", "數字過多，拒絕送出", "姓名寫法共含四位以上數字（任何 Unicode 數字，不論是否相連）；不送出，只記錄；不改寫，也不以其他查詢遞補。", "SearchQueries.Build", Sources + "#grounding-search-source-3"),
        ("SEARCH_RUN_STATUS", "QUEUED", "排隊中", "搜尋工作已排入，尚未執行。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_RUN_STATUS", "WAITING", "等待頁面", "已搜尋，等待保留的網頁讀完。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_RUN_STATUS", "COMPLETED", "完成", "搜尋完成，找到的網頁已依規則讀入或不讀入案件。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_RUN_STATUS", "FAILED", "失敗", "搜尋工作進入 DEAD_LETTER，problem 為其錯誤碼；案件繼續（resume）時另開新的搜尋。", "SearchService", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "ALLOWED", "允許讀取", "網址符合網頁網址規則，正規化網址的主機在允許清單（Search:AllowedHosts），且是此正規化網址的第一筆；網頁排入讀取或沿用一天內已讀的結果。", "SearchFilter.Judge", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "NOT_ALLOWED", "主機不在允許清單", "正規化網址的主機不等於允許清單的任何主機，也不在任何以點開頭的項目之下；不讀取。", "SearchFilter.Judge", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "DUPLICATE_URL", "網址重複", "較前的查詢或名次已保留同一正規化網址；不再讀取。", "SearchFilter.Judge", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "URL_REFUSED", "網址不符規則", "網址不是絕對 http／https、含帳號密碼、埠不是 80／443、主機不是有效的主機名稱或超過 2,048 字（記錄時截為 2,048 字）；rule 為不符的規則，不讀取；搜尋服務未給網址時 rule 為 no URL，網址為 null。", "SearchFilter.Judge", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "LINK_UNRESOLVED", "連結未能解析", "搜尋服務引用的轉址連結未解析為真實網址：轉址的某一步或最終網址未通過網址檢查（URL_NOT_ALLOWED：非 http／https、私有位址等）、主機查不到或連線失敗（UNREACHABLE）、轉址超過 5 次（TOO_MANY_REDIRECTS）或回應不是轉址（HTTP_STATUS:<狀態碼>）；rule 為該網頁問題碼，網址為 null（轉址連結不保存），不讀取。", "SearchFilter.Judge", Sources + "#grounding-search-source-3"),
        ("SEARCH_RESULT_OUTCOME", "NOT_SUBMITTED", "未能送交讀取", "符合 ALLOWED 的條件，但搜尋服務回答後網頁未能送交讀取（再試仍失敗）；答案照樣保存，不再付費查詢，此網頁未讀取，計入未讀取的網頁數，不得視為查無相關網頁。", "GroundingSearch", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "PINNED", "固定為案件輸入", "搜尋的網頁：已讀（READ），轉址後的最終網址主機在允許清單，且網頁判斷不是 NOT_NEGATIVE（含 UNANSWERED 與未設定判斷模型）；固定為案件輸入（搜尋網頁_<documentId>.json），網頁上的人以檢索方式 SOURCE_SEARCH 比對。案件網址（pageUrls）的網頁已讀即固定為案件輸入（網頁_<documentId>.json），以 SOURCE_PAGE 比對；負面新聞名單的來源網址的網頁則為該名單的附加新聞，網頁上的人不另比對。", "FoundPages.Use", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "ASSESSED_NOT_NEGATIVE", "判斷為非負面，不讀入", "搜尋的網頁判斷為 NOT_NEGATIVE：只記錄，不讀入案件，網頁上的人不比對（與收到網址不同：收到網址仍完整讀入）。", "FoundPages.Use", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "DOCUMENT_NOT_READ", "網頁未讀到", "網頁為 REFUSED 或 FAILED，或沒有此編號的網頁（案件網址的，包括只有訂閱者登入才能開啟的網址或轉到這種網址的網頁，不送出讀取，已讀的也不使用；或搜尋的網頁已超過暫存時限）；不讀入案件。", "FoundPages.Use", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "PAGE_OFF_ALLOWLIST", "轉址後離開允許清單", "搜尋的網頁已讀，但轉址後的最終網址主機不在允許清單（與搜尋結果網址同一判斷）；不讀入案件。", "FoundPages.Use", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "DOCUMENT_NOT_SETTLED", "等待逾時，網頁未讀完", "搜尋後 Search:MaxWaitMinutes（預設 60 分鐘），或案件收到網址後 CaseDocuments:MaxWaitMinutes（預設 60 分鐘），網頁仍為 PENDING；以已讀完的網頁完成，此網頁不讀入案件。", "FoundPages.NotSettled", Sources + "#grounding-search-source-3"),
        ("DOCUMENT_OUTCOME", "NOT_THE_ARTICLE", "不是原報導的網頁", "負面新聞名單的來源網址已讀，但轉址後的網址不是原網址的同一頁（首頁、分類頁、同意或登入頁、其他路徑或其他文章）；主機只差 www. 或 m.、http 或 https、結尾的斜線與分享參數不算不同。網頁檔仍留在案件輸入，但不作為新聞、身分或法律階段的證據，網頁上的人也不比對。", "PageUrl.SameArticle", Screening + "#attached-urls"),
    ]);
}
