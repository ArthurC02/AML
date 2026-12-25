using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.State;

public sealed record HitLine(
    [property: Description("hit 編號")] int HitNumber,
    [property: Description("名單編號（/api/v1/profiles 路由使用）")] ProfileId ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
    [property: Description("名單主要姓名")][property: Sensitivity(Sensitivity.Personal)] string? ProfileName,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("系統身分判斷")] IdentityDecision IdentityDecision,
    [property: Description("此 revision 的 hit 摘要連結")] string Link);

public sealed record CaseDetail(
    [property: Description("案件")] CaseRecord Case,
    [property: Description("生效 revision 的完整紀錄；尚無生效 revision 時為 null")] AnalysisRecord? Effective,
    [property: Description("revision 清單的連結")] string Revisions,
    [property: Description("讀取案件網址（pageUrls）的工作；案件沒有此工作時省略")] PageReadingJob? PageReading = null);

/// <summary>The pages of a Case's URLs (<see cref="RequestedPage"/>) by what they gave its first revision.</summary>
public sealed record PageUrlCounts(
    [property: Description("已讀完並固定為案件輸入的網頁數（PINNED）")] int Pinned,
    [property: Description("仍在讀取的網頁數：PIN_CASE_PAGES 工作讀完後寫入新的 revision")] int Pending,
    [property: Description("未讀入案件的網頁數（PAGE_NOT_READ）")] int NotRead)
{
    public static PageUrlCounts Of(IReadOnlyList<RequestedPage> pages) =>
        new(pages.Count(p => p.Use == PageOutcome.Pinned), pages.Count(p => p.Use is null), pages.Count(p => p.Use is not null and not PageOutcome.Pinned));
}

/// <summary>The Case's PIN_CASE_PAGES job (external-sources.md#received-url-source-2), as its job row stands.</summary>
public sealed record PageReadingJob(
    [property: Description("工作編號")] JobId JobId,
    [property: Description("工作所在的批次編號：工作為 DEAD_LETTER 時，以 POST /api/v1/batches/{batchId}/rerun 重新執行")] BatchId BatchId,
    [property: Description("工作狀態：PENDING（等待執行，或網頁仍在讀取而延後）、RUNNING、SUCCEEDED、DEAD_LETTER；PENDING 與 RUNNING 表示仍有網頁在讀取")] string Status,
    [property: Description("工作寫入的 revision；尚未完成或未寫入時為 null")] int? Revision,
    [property: Description("最近一次的錯誤或延後代碼（如 CASE_PAGES_PENDING），見 /api/v1/codes；完成時為 null")] string? ErrorCode);

public sealed record CaseSummary(
    [property: Description("案件編號")] CaseId CaseId,
    [property: Description("受檢對象參考碼：呼叫端的不透明參考，不得為客戶編號或證件號碼")] string SubjectRef,
    [property: Description("觸發事件編號")] TriggerEventId TriggerEventId,
    [property: Description("案件狀態")] CaseStatus Status,
    [property: Description("最新 revision")] int CurrentRevision,
    [property: Description("生效 revision；尚無完整分析時為 null")] int? EffectiveRevision,
    [property: Description("生效 revision 的分析時間")] DateTimeOffset? EffectiveAt,
    [property: Description("有比生效 revision 更新但未完成的 revision")] bool NewerRevisionIncomplete,
    [property: Description("案件層級結果；尚無生效 revision 時為 null")] ScreeningAssessment? Result,
    [property: Description("結論句")] string Conclusion,
    [property: Description("各 hit 一行，依優先序再依編號，最多 10 筆")] IReadOnlyList<HitLine>? Hits,
    [property: Description("未列出的 hit 數")] int? Omitted,
    [property: Description("缺名單資料，或名單搜尋超過 100 筆上限，而無法評估的名單鍵")] IReadOnlyList<ProfileKey>? NotEvaluatedProfiles,
    [property: Description("完整紀錄：生效 revision，沒有時為最新 revision")] string? Revision,
    [property: Description("revision 清單的連結")] string Revisions,
    [property: Description("建立案件時收到的網址（pageUrls）：已固定、仍在讀取與未讀入的網頁數；只在建立案件的回應中")] PageUrlCounts? PageUrls = null,
    [property: Description("讀取案件網址的工作；案件沒有此工作時省略")] PageReadingJob? PageReading = null,
    [property: Description("案件最近一次裁判書查詢未查到什麼；complete 為 false 時不得將 result 視為查無裁判書；從未查詢時省略")] LatestLookupState? JudgmentLookup = null,
    [property: Description("案件最近一次網頁搜尋未讀取什麼；不是 COMPLETED 或 pagesNotRead 大於 0 時，不得將 result 視為查無相關網頁；從未搜尋時省略")] LatestSearchState? WebSearch = null);

/// <summary>The Case's latest judgment lookup as its run stands: later than the effective revision's when it wrote none.</summary>
public sealed record LatestLookupState(
    [property: Description("查詢編號（GET /api/v1/cases/{caseId}/lookups/{lookupId}）")] LookupId LookupId,
    [property: Description("QUEUED 尚未執行；COMPLETED 已查詢；NOT_SUPPORTED 受檢對象是法人，未送出查詢；FAILED 查詢失敗")] LookupRunStatus Status,
    [property: Description("true：已查詢且沒有任何缺漏原因；尚未執行或失敗時為 false")] bool Complete,
    [property: Description("缺漏原因代碼（JUDGMENT_LOOKUP_GAP、LOOKUP_INCOMPLETE）；完整時為空，QUEUED、FAILED 時省略")] IReadOnlyList<string>? Incomplete,
    [property: Description("姓名索引的讀取時間與裁判書的收集範圍；未送出查詢、QUEUED、FAILED 時省略")] LookupCoverage? Coverage)
{
    public static LatestLookupState? Of(JudgmentLookupRun? run) =>
        run is null ? null : new(run.LookupId, run.Status, run.Result is { Complete: true }, run.Result?.Incomplete, run.Result?.Coverage);
}

/// <summary>The Case's latest grounding search as its run stands.</summary>
public sealed record LatestSearchState(
    [property: Description("搜尋編號（GET /api/v1/cases/{caseId}/searches/{searchId}）")] SearchId SearchId,
    [property: Description("QUEUED 尚未執行；WAITING 等待網頁讀完；COMPLETED 完成；FAILED 搜尋失敗")] SearchRunStatus Status,
    [property: Description("應讀而未讀取的網頁數；大於 0 時不得視為查無相關網頁；完成前省略")] int? PagesNotRead)
{
    public static LatestSearchState? Of(SearchRun? run) => run is null ? null : new(run.SearchId, run.Status, run.PagesNotRead);
}

public sealed record EvidenceLine(
    [property: Description("證據群組")] EvidenceGroup Group,
    [property: Description("比對狀態")] ComparisonStatus Status,
    [property: Description("強度")] Strength Strength,
    [property: Description("細節代碼，見 /api/v1/codes")] string? Detail);

public sealed record HitSummary(
    [property: Description("hit 編號")] int HitNumber,
    [property: Description("所屬 revision")] int Revision,
    [property: Description("名單編號（/api/v1/profiles 路由使用）")] ProfileId ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
    [property: Description("名單主要姓名")][property: Sensitivity(Sensitivity.Personal)] string? ProfileName,
    [property: Description("成立（HIT）的名單條件類型")] IReadOnlyList<ListType>? SourceConditions,
    [property: Description("系統身分判斷")] IdentityDecision IdentityDecision,
    [property: Description("第一階段硬衝突代碼；是否因來源品質降級見理由碼")] string? HardConflict,
    [property: Description("第三階段決策表列號")] int? Stage3Row,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("身分判斷的理由碼，見 /api/v1/codes")] IReadOnlyList<string>? ReasonCodes,
    [property: Description("決定性證據，最多 3 筆：直接證件相符為證件；姓名與出生日期直接相符為出生日期；比對權重判定是同一人與第三階段第 2～5 列為依強度排序的支持；其他情況為細節代碼列在理由碼中的衝突，依理由碼順序")] IReadOnlyList<EvidenceLine>? DecisiveEvidence,
    [property: Description("第三階段第 6 列且沒有不一致時的說明")] string? EvidenceNote,
    [property: Description("對比式解釋，見 hit 明細")] IReadOnlyList<WouldChangeIf>? WouldChangeIf,
    [property: Description("hit 明細的連結")] string Detail);

public sealed record RevisionLine(
    [property: Description("revision 編號")] int Revision,
    [property: Description("分析時間")] DateTimeOffset CreatedAt,
    [property: Description("案件層級結果")] ScreeningAssessment CaseResult,
    [property: Description("是否為生效 revision")] bool Effective,
    [property: Description("與前一個生效 revision 的變更數；之前沒有生效的 revision 或沒有解釋時為 null")] int? Changes);

public sealed record CasePage(
    [property: Description("Case，依建立時間再依案件編號")] IReadOnlyList<CaseRecord> Items,
    [property: Description("下一頁的 pageToken；最後一頁為 null")] string? NextPageToken);

// A summary only leaves detail out, never adds any, and never includes an Identifier field.
public static class CaseViews
{
    public const int MaxHits = 10;
    public const int MaxEvidence = 3;

    public static string HitLink(CaseId caseId, int hit, int revision) => $"{BusinessApi.Root}/cases/{caseId}/hits/{hit}?revision={revision}&view=summary";

    public static string RevisionsLink(CaseId caseId) => $"{BusinessApi.Root}/cases/{caseId}/revisions";

    public static string RevisionLink(CaseId caseId, int revision) => $"{RevisionsLink(caseId)}/{revision}";

    private static IReadOnlyList<T>? NullIfEmpty<T>(IReadOnlyList<T> items) => items.Count == 0 ? null : items;

    public static CaseSummary Summary(CaseRecord c, AnalysisRecord? effective)
    {
        if (effective is null) return SummaryWithoutEffective(c);

        var hits = effective.Explanation?.Hits ?? [];
        var lines = HitLinesByPriority(c.CaseId, effective.Revision, hits);
        var newer = c.EffectiveRevision is { } e && c.CurrentRevision > e;
        return new(c.CaseId, c.SubjectRef, c.TriggerEventId, c.Status, c.CurrentRevision, effective.Revision, effective.CreatedAt, newer,
            effective.CaseResult, Conclusion(c, effective, hits, newer), NullIfEmpty(lines.Take(MaxHits).ToList()), lines.Count > MaxHits ? lines.Count - MaxHits : null,
            NullIfEmpty(effective.Result.NotEvaluatedProfiles), RevisionLink(c.CaseId, effective.Revision), RevisionsLink(c.CaseId));
    }

    private static CaseSummary SummaryWithoutEffective(CaseRecord c)
    {
        var neverAnalyzed = c.CurrentRevision == 0;
        return new(c.CaseId, c.SubjectRef, c.TriggerEventId, c.Status, c.CurrentRevision, null, null, false, null,
            neverAnalyzed ? CaseViewWords.NeverAnalyzed : CaseViewWords.NoEffectiveResult(c.CurrentRevision),
            null, null, null, neverAnalyzed ? null : RevisionLink(c.CaseId, c.CurrentRevision), RevisionsLink(c.CaseId));
    }

    // A HIT pair first: it is never left out while a REVIEW or lower pair is shown.
    private static List<HitLine> HitLinesByPriority(CaseId caseId, int revision, IReadOnlyList<HitExplanation> hits) =>
        hits.OrderBy(h => h.PairResult != ScreeningAssessment.Hit).ThenBy(h => h.ReviewPriority ?? (ReviewPriority)int.MaxValue).ThenBy(h => h.HitNumber)
            .Select(h => new HitLine(h.HitNumber, h.ProfileKey.Id, h.ProfileKey, h.ProfileName, h.PairResult, h.ReviewPriority, h.IdentityDecision, HitLink(caseId, h.HitNumber, revision)))
            .ToList();

    private static string Conclusion(CaseRecord c, AnalysisRecord effective, IReadOnlyList<HitExplanation> hits, bool newerRevisionIncomplete)
    {
        // The hits counted by label, in the labels' own order, each label once.
        var counts = hits.CountBy(h => ResultLabels.Of(h.PairResult)).ToDictionary();
        var byResult = ResultLabels.InOrder.Where(counts.ContainsKey).Select(label => CaseViewWords.LabelCount(label, counts[label]));
        return CaseViewWords.Conclusion(ResultLabels.Of(effective.CaseResult), EnumCodes.Code(effective.CaseResult), effective.Revision, hits.Count, string.Concat(byResult))
            + (RequestedPages.NotRead(effective.Result.RequestedPages) is > 0 and var notRead ? CaseViewWords.PagesNotRead(effective.Result.RequestedPages!.Count, notRead) : "")
            + CaseViewWords.Added(JudgmentLookupWords.Said(effective.Result.JudgmentLookup))
            + CaseViewWords.Added(SearchWords.Said(effective.Result.LatestSearch))
            + (newerRevisionIncomplete ? CaseViewWords.NewerIncomplete(c.CurrentRevision) : "");
    }

    public static HitSummary Hit(CaseId caseId, int revision, HitExplanation h)
    {
        var decisive = DecisiveEvidence(h);
        return new(h.HitNumber, revision, h.ProfileKey.Id, h.ProfileKey, h.ProfileName,
            NullIfEmpty(h.SourceConditions.Where(s => s.Status == ConditionStatus.Hit).Select(s => s.Type).ToList()),
            h.IdentityDecision, h.HardConflict, h.Stage3Row, h.PairResult, h.ReviewPriority, NullIfEmpty(h.ReasonCodes), NullIfEmpty(decisive),
            decisive.Count == 0 && h.Stage3Row == Stage3Rows.NoSupport ? CaseViewWords.PrerequisitesOnly : null, NullIfEmpty(h.WouldChangeIf),
            $"{BusinessApi.Root}/cases/{caseId}/hits/{h.HitNumber}?view=detail&revision={revision}");
    }

    // A hard conflict, or a non-Person record without comparable entity identifiers, leaves no stage 3 row; a rule with no evidence of its own (death before birth) yields none.
    private static List<EvidenceLine> DecisiveEvidence(HitExplanation h) =>
        h.IdentityDecision == IdentityDecision.Match
            ? (h.ReasonCodes is [var first, ..] ? first : null) switch
            {
                // The match weight's MATCH rests on its supports: the strongest, as a stage 3 row decided by support.
                ReasonCodes.FsWeightMatch => StrongestSupport(h),
                DirectNameBirthMatch.Reason => SupportIn(h, EvidenceGroup.DateOfBirth),
                DirectDocumentMatch.Reason => SupportIn(h, EvidenceGroup.Document),
                DirectDocumentBirthMatch.Reason => [.. SupportIn(h, EvidenceGroup.Document), .. SupportIn(h, EvidenceGroup.DateOfBirth)],
                ReasonCodes.DirectEntityIdentifierMatch => SupportIn(h, EvidenceGroup.EntityIdentifier),
                // This view also reads revisions stored by older builds, whose first code may be in another form (a code with
                // its note attached): no decisive lines then, rather than a guess at the rule; the reason codes still show it.
                _ => [],
            }
        : Stage3Rows.IsDecidedBySupport(h.Stage3Row) ? StrongestSupport(h) : ConflictsInReasonCodeOrder(h);

    private static List<EvidenceLine> SupportIn(HitExplanation h, EvidenceGroup g) => h.Support.Where(e => e.Group == g).Select(Line).ToList();

    private static List<EvidenceLine> StrongestSupport(HitExplanation h) =>
        h.Support.OrderByDescending(e => e.Strength).Take(MaxEvidence).Select(Line).ToList();

    private static List<EvidenceLine> ConflictsInReasonCodeOrder(HitExplanation h)
    {
        var codes = h.ReasonCodes.ToList();
        return h.Conflicts.Select(e => (e, Rank: e.Detail is { } d ? codes.IndexOf(CodeCatalog.Key(d)) : -1))
            .Where(x => x.Rank >= 0).OrderBy(x => x.Rank).Take(MaxEvidence).Select(x => Line(x.e)).ToList();
    }

    private static EvidenceLine Line(Evidence e) => new(e.Group, e.Status, e.Strength, e.Detail);
}
