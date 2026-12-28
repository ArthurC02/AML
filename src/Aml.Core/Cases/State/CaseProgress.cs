using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.State;

public sealed record SourceNotChecked(
    [property: Description("未查完的來源")] CaseSource Source,
    [property: Description("原因代碼，見 /api/v1/codes：ADVERSE_NEWS 為 DOCUMENT_OUTCOME、UNREAD_NEWS，JUDGMENTS 為 JUDGMENT_LOOKUP_GAP、LOOKUP_INCOMPLETE，WEB_SEARCH 為 SEARCH_QUERY_OUTCOME、DOCUMENT_OUTCOME；來源沒有執行時為 SOURCE_GAP，其工作失敗時為 JOB_ERROR")] string Reason);

public sealed record FailedWork(string Problem, DateTimeOffset At, bool OfAnalysis);

public sealed record CaseStanding(CaseRecord Case, bool HasOpenWork, FailedWork? Failed)
{
    public FailedWork? EndedBy() => HasOpenWork ? null : Failed;
}

public sealed record CaseProgress(
    [property: Description("RUNNING：系統仍會寫入新的 revision，result 不是最終結果；FINISHED：系統不會再自動讀取任何來源")] ProgressState State,
    [property: Description("最新 revision 之後的流程步驟，見 /api/v1/codes 的 CASE_STEP；FINISHED 而步驟不是 DECIDED 或 LEFT_TO_REVIEWER 時，此步驟的工作失敗，見 problem；尚無 revision，或最近一次分析失敗時省略")] CaseStep? Step,
    [property: Description("進入此步驟的時間；工作失敗時為失敗的時間")] DateTimeOffset Since,
    [property: Description("未查完的來源與其原因，每項一次；所列來源不得視為查無資料；沒有時省略")] IReadOnlyList<SourceNotChecked>? NotChecked = null,
    [property: Description("案件因工作失敗而結束時的錯誤碼（JOB_ERROR）；沒有 step 時是分析失敗，result 不含最近一次送出的檔案；以 POST /api/v1/cases/{caseId}/resume 繼續；沒有失敗時省略")] string? Problem = null)
{
    public static CaseProgress Of(CaseStanding standing, AnalysisRecord? latest, CaseWorkflow workflow)
    {
        var failed = standing.EndedBy();
        CaseStep? step = latest is null || failed is { OfAnalysis: true } ? null : workflow.StepAfter(latest);
        var unread = latest is null || standing.HasOpenWork ? [] : Unread(latest, workflow, source => step == source ? failed : null);
        SourceNotChecked[] gaps = latest is null ? [] : [.. Recorded(latest).Concat(unread).OrderBy(gap => gap.Source)];
        return new(standing.HasOpenWork ? ProgressState.Running : ProgressState.Finished, step, failed?.At ?? latest?.CreatedAt ?? standing.Case.CreatedAt,
            gaps.Length == 0 ? null : gaps, failed?.Problem);
    }

    private static IEnumerable<SourceNotChecked> Unread(AnalysisRecord latest, CaseWorkflow workflow, Func<CaseStep, FailedWork?> failedAt)
    {
        var stillOpen = latest.Result.Alerts.Any(alert => alert.PairResult == ScreeningAssessment.Review);
        return
        [
            .. Gaps(CaseSource.AdverseNews, failedAt(CaseStep.ReadNews) is { } unread ? [unread.Problem] : []),
            .. Gaps(CaseSource.Judgments, stillOpen && latest.Result.JudgmentLookup is null ? [Reason(workflow.LooksUpJudgments, failedAt(CaseStep.LookUpJudgments))] : []),
            .. Gaps(CaseSource.WebSearch, stillOpen && latest.Result.LatestSearch is null ? [Reason(workflow.SearchesWeb, failedAt(CaseStep.SearchWeb))] : []),
        ];
    }

    private static string Reason(bool configured, FailedWork? own) =>
        own?.Problem ?? EnumCodes.Code(configured ? SourceGap.EarlierSourceFailed : SourceGap.SourceNotConfigured);

    public IReadOnlyList<SourceNotChecked> NotRecordedIn(AnalysisRecord latest) => [.. (NotChecked ?? []).Except(Recorded(latest))];

    private static IEnumerable<SourceNotChecked> Recorded(AnalysisRecord revision) =>
    [
        .. Gaps(CaseSource.AdverseNews, NewsNotChecked(revision)),
        .. Gaps(CaseSource.Judgments, revision.Result.JudgmentLookup?.Incomplete ?? []),
        .. Gaps(CaseSource.WebSearch, revision.Result.LatestSearch?.NotChecked() ?? []),
    ];

    private static IEnumerable<string> NewsNotChecked(AnalysisRecord revision) =>
        (revision.Result.RequestedDocuments ?? []).Select(page => page.Use).OfType<DocumentOutcome>().Where(use => use != DocumentOutcome.Pinned).Select(EnumCodes.Code)
            .Concat(revision.Explanation.NewsNotRead() is UnreadNews.WaitOver ? [EnumCodes.Code(UnreadNews.WaitOver)] : []).Distinct();

    private static IEnumerable<SourceNotChecked> Gaps(CaseSource source, IEnumerable<string> reasons) => reasons.Select(reason => new SourceNotChecked(source, reason));
}
