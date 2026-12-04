using System.ComponentModel;
using Aml.Core.Assessment;
using Aml.Core.Cases;
using Aml.Core.Explanation;

namespace Aml.Core.CaseState;

public sealed record CaseRecord(
    [property: Description("案件編號")] string CaseId,
    [property: Description("受檢對象參考碼：呼叫端的不透明參考，不得為客戶編號或證件號碼")] string SubjectRef,
    [property: Description("觸發事件編號")] string TriggerEventId,
    [property: Description("案件狀態")] CaseStatus Status,
    [property: Description("最新 revision")] int CurrentRevision,
    [property: Description("生效 revision；尚無完整分析時為 null")] int? EffectiveRevision,
    [property: Description("建立時間")] DateTimeOffset CreatedAt,
    [property: Description("更新時間")] DateTimeOffset UpdatedAt);

public sealed record AnalysisRecord(
    [property: Description("案件編號")] string CaseId,
    [property: Description("revision 編號")] int Revision,
    [property: Description("執行狀態；PARTIAL 不會成為生效 revision")] ExecutionStatus ExecutionStatus,
    [property: Description("案件層級結果")] ScreeningAssessment CaseResult,
    [property: Description("分析結果")] CaseAnalysis Result,
    [property: Description("解釋")] CaseExplanation? Explanation,
    [property: Description("沿革：輸入檔、名單版本與規則版本")] AnalysisLineage? Lineage,
    [property: Description("資料品質指標")] AnalysisQuality? Quality,
    [property: Description("分析時間")] DateTimeOffset CreatedAt);
