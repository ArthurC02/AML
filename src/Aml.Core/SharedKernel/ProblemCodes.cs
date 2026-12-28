using Entry = (string Kind, string Code, string Name, string Description, string Rule, string Doc);

namespace Aml.Core.SharedKernel;

public static class ProblemCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string NotFound = "NOT_FOUND";
    public const string HttpError = "HTTP_ERROR";
    public const string InternalError = "INTERNAL_ERROR";

    private const string Errors = "docs/feature/pipeline-api-and-batch.md#errors";

    public static readonly Entry InvalidRequestEntry =
        ("PROBLEM", InvalidRequest, "請求無效", "參數或內容不符合端點要求；依 fix 修正後重送。", "Api", Errors);

    public static readonly Entry NotFoundEntry =
        ("PROBLEM", NotFound, "找不到", "案件、revision、批次、名單、網頁或路徑不存在。", "Api", Errors);

    public static readonly Entry HttpErrorEntry =
        ("PROBLEM", HttpError, "HTTP 錯誤", "其他 4xx，例如方法不允許；依 status 處理。", "Api", Errors);

    public static readonly Entry InternalErrorEntry =
        ("PROBLEM", InternalError, "系統錯誤", "未預期的錯誤；不需修改請求，稍後重試或通報。", "Api", Errors);

    public static readonly Entry PlatformUnavailableEntry =
        ("PROBLEM", PlatformUnavailableException.Code, "公開資料平台無法使用", "設定 Platform:Url 時，讀取附加新聞法律階段與摘要（digest）並保存收到網頁的公開資料平台連不上、逾時（Platform:TimeoutSeconds）、回應 5xx、408、429，或回應 200 卻不是 JSON、或本主機讀不懂（schemaVersion 或代碼不同，兩主機版本不一致）（503）；本主機取不到身分權杖（identity token，未送出請求）、平台拒絕本主機的身分（401、403，剛授予的權限需數分鐘生效），以及平台上新聞模型失敗（平台回應 500）亦以此碼到達。POST /api/v1/documents 與 GET /api/v1/documents/{documentId} 以此回應，不需修改請求，稍後重送。建立案件、重新分析與批次送出不以此回應：照常分析並寫入 revision，未取得的網頁列為仍在讀取，未判讀的新聞帶 STAGE_NEWS_NOT_READ，由 PIN_CASE_DOCUMENTS 工作補讀。平台對外的服務（Platform:Role 為 evidence-api）得不到內部 search 服務的回應時，平台自身亦以此碼回應（503）。工作以此為 errorCode：ANALYZE_CASE 依重試預算重試，最後一次嘗試照常寫入 revision；PIN_CASE_DOCUMENTS 延後，不計入嘗試，最多等待 CaseDocuments:MaxWaitMinutes；SEARCH_WEB 與 LOOK_UP_JUDGMENTS 的搜尋或查詢本身依重試預算重試，預算用盡後進入 DEAD_LETTER。Platform:TimeoutSeconds 不短於工作剩餘時間時，平台無回應的嘗試由工作自身期限先結束，記為 TIMEOUT。", "PlatformNewsStageReadings", Errors);

    public static readonly IReadOnlyList<Entry> All =
        [InvalidRequestEntry, NotFoundEntry, HttpErrorEntry, InternalErrorEntry, PlatformUnavailableEntry];
}
