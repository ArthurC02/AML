using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record CaseAnalysis(
    [property: Description("每筆名單一個警示")] IReadOnlyList<Alert> Alerts,
    [property: Description("缺名單資料，或名單搜尋超過 100 筆上限，而無法評估的名單鍵；有任何一筆時 revision 不完整")] IReadOnlyList<ProfileKey> NotEvaluatedProfiles,
    [property: Description("自輸入檔讀入的舊決定，從不成為系統判斷")] IReadOnlyList<ImportedDecision> ImportedDecisions,
    [property: Description("分析所用的網頁與裁判書：每份文件每個人與受檢對象姓名的比對，候選人與非候選人都列出；負面新聞名單的來源網址的網頁是該名單的附加新聞，不列於此；都沒有時省略")] IReadOnlyList<DocumentScreening>? Documents = null,
    [property: Description("名單搜尋（searchList）找到的候選名單與途徑；案件未要求搜尋時省略")] IReadOnlyList<RetrievedProfile>? Retrieved = null,
    [property: Description("案件的網址（pageUrls，其後為負面新聞名單的來源網址）：每頁的編號、狀態與用途，依收到的順序；案件沒有網址時省略")] IReadOnlyList<RequestedDocument>? RequestedDocuments = null,
    [property: Description("疑似名單表中無法讀取的列（格數不足或編號不是數字）在案件資訊的行號，從 1 起算；有任何一列時 revision 不完整，沒有時省略")] IReadOnlyList<int>? UnreadCandidateRows = null,
    [property: Description("案件最近一次裁判書查詢的結果：是否完整、缺漏原因、收集範圍、未比對的人數與裁判書；案件未查詢裁判書時省略")] JudgmentLookup? JudgmentLookup = null,
    [property: Description("案件最近一次寫入 revision 的網頁搜尋、其未得到回答的查詢的原因與未讀取的網頁數；沒有時省略")] LatestSearch? LatestSearch = null)
{
    [property: Description("儲存格式版本")]
    public int SchemaVersion { get; init; } = StoredFormat.Version;

    public ScreeningAssessment CaseResult()
    {
        if (NotEvaluatedProfiles.Count > 0 || UnreadCandidateRows is { Count: > 0 }) return ScreeningAssessment.NotEvaluated;
        return Alerts.Count == 0 ? ScreeningAssessment.NoHit : Alerts.Max(alert => alert.PairResult);
    }

    public bool IsComplete() => CaseResult() != ScreeningAssessment.NotEvaluated;

    public int DocumentsNotRead() => (RequestedDocuments ?? []).Count(document => document.Use != DocumentOutcome.Pinned);

    public bool AwaitsDocuments() => Cases.RequestedDocuments.Pending(RequestedDocuments).Count > 0;

    public CaseAnalysis AskedAgain(DateTimeOffset now) => this with
    {
        RequestedDocuments = RequestedDocuments is null ? null : [.. RequestedDocuments.Select(document => document.AskedAgain(now))],
        JudgmentLookup = JudgmentLookup?.MayFindMore() == true ? null : JudgmentLookup,
        LatestSearch = LatestSearch?.MayFindMore() == true ? null : LatestSearch,
    };

    public bool LeavesNothingToReview() => IsComplete() && Alerts.All(alert => alert.LeavesNothingToReview());

    public bool StageAnswerMissing() => Alerts.SelectMany(alert => alert.Conditions).Any(condition => condition.StageAnswerMissing());
}
