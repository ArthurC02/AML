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

    public static readonly IReadOnlyList<(string Kind, string Code, string Name, string Description, string Rule, string Doc)> All =
        [InvalidRequestEntry, NotFoundEntry, HttpErrorEntry, InternalErrorEntry];
}
