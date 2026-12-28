using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.Search;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.State;

public sealed record SourceNotChecked(
    [property: Description("未查完的來源")] CaseSource Source,
    [property: Description("原因代碼，見 /api/v1/codes：ADVERSE_NEWS 為 DOCUMENT_OUTCOME、UNREAD_NEWS，JUDGMENTS 為 JUDGMENT_LOOKUP_GAP、LOOKUP_INCOMPLETE，WEB_SEARCH 為 SEARCH_QUERY_OUTCOME、DOCUMENT_OUTCOME；來源沒有執行時為 SOURCE_GAP，其工作失敗時為 JOB_ERROR")] string Reason);

public sealed record FailedWork(string Problem, DateTimeOffset At);

public sealed record CaseWork(JudgmentLookupRun? Lookup, SearchRun? Search, FailedWork? Pages, FailedWork? Advance)
{
    public FailedWork? FailedAt(CaseStep step, DateTimeOffset since) => step switch
    {
        CaseStep.ReadNews => Pages,
        CaseStep.LookUpJudgments when Lookup?.RequestedAt >= since => Failed(Lookup.Status == LookupRunStatus.Failed, Lookup.Problem, Lookup.CompletedAt),
        CaseStep.SearchWeb when Search?.RequestedAt >= since => Failed(Search.Status == SearchRunStatus.Failed, Search.Problem, Search.CompletedAt),
        CaseStep.LookUpJudgments or CaseStep.SearchWeb => Advance,
        _ => null,
    };

    public static FailedWork? Failed(bool failed, string? problem, DateTimeOffset? at) => failed ? new(problem!, at!.Value) : null;
}

public sealed record CaseProgress(
    [property: Description("RUNNING：系統仍會寫入新的 revision，result 不是最終結果；FINISHED：系統不會再自動讀取任何來源")] ProgressState State,
    [property: Description("最新 revision 之後的流程步驟，見 /api/v1/codes 的 CASE_STEP；FINISHED 而步驟不是 DECIDED 或 LEFT_TO_REVIEWER 時，此步驟的工作失敗，批次重跑後繼續；尚無 revision 時省略")] CaseStep? Step,
    [property: Description("進入此步驟的時間；步驟的工作失敗時為失敗的時間")] DateTimeOffset Since,
    [property: Description("未查完的來源與其原因，每項一次；所列來源不得視為查無資料；沒有時省略")] IReadOnlyList<SourceNotChecked>? NotChecked = null)
{
    public static CaseProgress BeforeAnalysis(CaseRecord opened) => new(ProgressState.Running, null, opened.CreatedAt);

    public static CaseProgress After(AnalysisRecord revision, CaseWorkflow workflow, CaseWork work)
    {
        var step = workflow.StepAfter(revision);
        var failed = work.FailedAt(step, revision.CreatedAt);
        var finished = failed is not null || step is CaseStep.Decided or CaseStep.LeftToReviewer;
        var stillOpen = finished && revision.Result.Alerts.Any(alert => alert.PairResult == ScreeningAssessment.Review);
        IReadOnlyList<string> Unasked(bool configured, CaseStep own) => stillOpen ? [Reason(configured, Own(own))] : [];
        FailedWork? Own(CaseStep source) => step == source ? failed : null;
        List<SourceNotChecked> gaps =
        [
            .. Recorded(revision),
            .. Gaps(CaseSource.AdverseNews, Own(CaseStep.ReadNews) is { } unread ? [unread.Problem] : []),
            .. Gaps(CaseSource.Judgments, revision.Result.JudgmentLookup is null ? Unasked(workflow.LooksUpJudgments, CaseStep.LookUpJudgments) : []),
            .. Gaps(CaseSource.WebSearch, revision.Result.LatestSearch is null ? Unasked(workflow.SearchesWeb, CaseStep.SearchWeb) : []),
        ];
        gaps = [.. gaps.OrderBy(gap => gap.Source)];
        return new(finished ? ProgressState.Finished : ProgressState.Running, step, failed?.At ?? revision.CreatedAt, gaps.Count == 0 ? null : gaps);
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
