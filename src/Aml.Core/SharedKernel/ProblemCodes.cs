namespace Aml.Core.SharedKernel;

/// <summary>The problems both hosts answer (RFC 9457, pipeline-api-and-batch.md#errors), listed in the code catalog.</summary>
public static class ProblemCodes
{
    public const string InvalidRequest = "INVALID_REQUEST";
    public const string NotFound = "NOT_FOUND";
    public const string HttpError = "HTTP_ERROR";
    public const string InternalError = "INTERNAL_ERROR";

    private const string Errors = "docs/feature/pipeline-api-and-batch.md#errors";

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) InvalidRequestEntry =
        ("PROBLEM", InvalidRequest, "請求無效", "參數或內容不符合端點要求；依 fix 修正後重送。", "Api", Errors);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) NotFoundEntry =
        ("PROBLEM", NotFound, "找不到", "案件、revision、批次、名單、網頁或路徑不存在。", "Api", Errors);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) HttpErrorEntry =
        ("PROBLEM", HttpError, "HTTP 錯誤", "其他 4xx，例如方法不允許；依 status 處理。", "Api", Errors);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) InternalErrorEntry =
        ("PROBLEM", InternalError, "系統錯誤", "未預期的錯誤；不需修改請求，稍後重試或通報。", "Api", Errors);

    public static readonly (string Kind, string Code, string Name, string Description, string Rule, string Doc) PlatformUnavailableEntry =
        ("PROBLEM", PlatformUnavailableException.Code, "公開資料平台無法使用", "設定 Platform:Url 時，讀取附加新聞法律階段與摘要（digest）並保存收到網頁的公開資料平台連不上、逾時（Platform:TimeoutSeconds）、回應 5xx、408、429，或回應 200 卻不是 JSON（503）；本主機取不到身分權杖（identity token，未送出請求）、平台拒絕本主機的身分（401、403，剛授予的權限需數分鐘生效），以及平台上新聞模型失敗（平台回應 500）亦以此碼到達。未分析，不寫入 revision。POST /api/v1/pages、GET /api/v1/pages/{pageId}，以及以 pageIds 指名網頁的 Case 或批次送出（整批拒絕）亦以此回應。平台對外的服務（Platform:Role 為 evidence-api）得不到內部 search 服務的回應時，平台自身亦以此碼回應（503）。不需修改請求，稍後重送。批次工作以此為 errorCode，依重試預算重試，預算用盡後進入 DEAD_LETTER；但 Platform:TimeoutSeconds 為預設值（等於 Batch:Timeout）時，平台無回應的批次嘗試由工作自身期限先結束，記為 TIMEOUT，逾時的 PLATFORM_UNAVAILABLE 只見於同步的 POST /api/v1/cases，或 Platform:TimeoutSeconds 短於工作剩餘時間時。", "PlatformNewsStageReadings", Errors);

    public static readonly IReadOnlyList<(string Kind, string Code, string Name, string Description, string Rule, string Doc)> All =
        [InvalidRequestEntry, NotFoundEntry, HttpErrorEntry, InternalErrorEntry, PlatformUnavailableEntry];
}
