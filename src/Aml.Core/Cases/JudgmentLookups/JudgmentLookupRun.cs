using System.ComponentModel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.JudgmentLookups;

public enum LookupRunStatus { Queued, Completed, NotSupported, Failed }

/// <summary>Never a name or a birth year.</summary>
public sealed record JudgmentLookupRun(
    [property: Description("查詢編號（隨機）")] LookupId LookupId,
    [property: Description("案件編號")] CaseId CaseId,
    [property: Description("QUEUED 工作未執行；COMPLETED 已查詢，是否完整見 result；NOT_SUPPORTED 受檢對象是法人，未送出查詢，不表示查無裁判書；FAILED 工作進入 DEAD_LETTER，problem 為其錯誤碼（批次重跑時回到 QUEUED）")] LookupRunStatus Status,
    [property: Description("FAILED 時工作的錯誤碼（JOB_ERROR）")] string? Problem,
    [property: Description("LOOK_UP_JUDGMENTS 工作")] JobId JobId,
    [property: Description("工作所屬批次（GET /api/v1/batches/{batchId}）")] BatchId BatchId,
    [property: Description("收到查詢要求的時間")] DateTimeOffset RequestedAt,
    [property: Description("收到查詢要求時案件的最新 revision")] int BasisRevision,
    [property: Description("完成或失敗的時間")] DateTimeOffset? CompletedAt = null,
    [property: Description("本次查詢自己寫入的 revision；結果與案件已有的查詢相同而未寫入時省略")] int? Revision = null,
    [property: Description("查詢結果；QUEUED、FAILED 時省略")] JudgmentLookup? Result = null);
