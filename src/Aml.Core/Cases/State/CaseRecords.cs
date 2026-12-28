using System.ComponentModel;
using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.State;

public sealed record CaseRecord(
    CaseId CaseId,
    string SubjectRef,
    TriggerEventId TriggerEventId,
    CaseStatus Status,
    int CurrentRevision,
    int? EffectiveRevision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    [Description("案件編號")]
    public CaseId CaseId { get; init; } = CaseId;

    [Description("受檢對象參考碼：呼叫端的不透明參考，不得為客戶編號或證件號碼")]
    public string SubjectRef { get; init; } = SubjectRef;

    [Description("觸發事件編號")]
    public TriggerEventId TriggerEventId { get; init; } = TriggerEventId;

    [Description("案件狀態")]
    public CaseStatus Status { get; } = (Status == CaseStatus.Open) == (EffectiveRevision is null) ? Status
        : throw new ArgumentException($"A Case with effective revision {EffectiveRevision?.ToString(CultureInfo.InvariantCulture) ?? "none"} is not {Status}.", nameof(Status));

    [Description("最新 revision")]
    public int CurrentRevision { get; } = CurrentRevision >= 0 ? CurrentRevision
        : throw new ArgumentOutOfRangeException(nameof(CurrentRevision), CurrentRevision, "A Case starts at revision 0.");

    [Description("生效 revision；尚無完整分析時為 null")]
    public int? EffectiveRevision { get; } = EffectiveRevision is null || (EffectiveRevision >= 1 && EffectiveRevision <= CurrentRevision) ? EffectiveRevision
        : throw new ArgumentOutOfRangeException(nameof(EffectiveRevision), EffectiveRevision, $"The effective revision is one from 1 to {CurrentRevision}.");

    [Description("建立時間")]
    public DateTimeOffset CreatedAt { get; init; } = CreatedAt;

    [Description("更新時間")]
    public DateTimeOffset UpdatedAt { get; init; } = UpdatedAt;

    public static CaseRecord Opened(NewCase asked, DateTimeOffset at) => new(asked.CaseId, asked.SubjectRef, asked.TriggerEventId, CaseStatus.Open, 0, null, at, at);

    public bool HasRevision() => CurrentRevision > 0;

    public bool HasNewerIncompleteRevision() => EffectiveRevision is { } effective && CurrentRevision > effective;

    public int NextRevision() => CurrentRevision + 1;

    public CaseRecord Accept(AnalysisRecord analysis)
    {
        if (analysis.CaseId != CaseId || analysis.Revision != NextRevision())
            throw new ArgumentException($"Revision {analysis.Revision} of Case {analysis.CaseId} is not the next revision of Case {CaseId} at revision {CurrentRevision}.", nameof(analysis));
        var (status, effective) = analysis.Result.IsComplete() ? (StatusBy(analysis.Result), analysis.Revision) : (Status, EffectiveRevision);
        return new(CaseId, SubjectRef, TriggerEventId, status, analysis.Revision, effective, CreatedAt, analysis.CreatedAt);
    }

    private static CaseStatus StatusBy(CaseAnalysis published) => published.LeavesNothingToReview() ? CaseStatus.Closed : CaseStatus.InReview;
}

public sealed record AnalysisRecord(
    [property: Description("案件編號")] CaseId CaseId,
    [property: Description("revision 編號")] int Revision,
    [property: Description("分析結果")] CaseAnalysis Result,
    [property: Description("解釋")] CaseExplanation Explanation,
    [property: Description("沿革：輸入檔、名單版本與規則版本")] AnalysisLineage Lineage,
    [property: Description("資料品質指標")] AnalysisQuality Quality,
    [property: Description("分析時間")] DateTimeOffset CreatedAt)
{
    [Description("案件層級結果")]
    public ScreeningAssessment CaseResult => Result.CaseResult();

    public bool AwaitsNews() => Result.AwaitsDocuments() || Explanation.NewsNotRead() is UnreadNews.Pending;
}
