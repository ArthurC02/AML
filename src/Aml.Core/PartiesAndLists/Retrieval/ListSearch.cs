using System.ComponentModel;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record RetrievedProfile(
    [property: Description("名單編號（不含 DJ: 前綴）")] ProfileId ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
    [property: Description("找到此名單的姓名（DOCUMENT 時為名單的第一個姓名）")][property: Sensitivity(Sensitivity.Personal)] string MatchedName,
    [property: Description("找到的途徑：DOCUMENT（同一可比對證件）、EXACT_ALIAS（姓名鍵相同）、READING（整個姓名讀音相同）或 ORG_STEM（受檢對象是法人：組織記錄的名稱主體相同，去除分支機構與一個公司類型後）")] string Route,
    [property: Description("檢索方式：INDEX_SEARCH（系統搜尋名單資料庫）")] RetrievalMode Mode = RetrievalMode.IndexSearch,
    [property: Description("此途徑的結果達上限被截斷（ORG_STEM 最多 100 筆，其餘未列出）時為 true")] bool Truncated = false);

public sealed record ListSearchSnapshot(
    [property: Description("搜尋時的名單資料庫版本")] long ListVersion,
    [property: Description("候選名單，依途徑（DOCUMENT、EXACT_ALIAS、READING、ORG_STEM）、姓名、名單鍵排序")] IReadOnlyList<RetrievedProfile> Candidates);

public static class ListSearch
{
    /// <summary>identity-adjudication.md#the-list-search-of-a-case</summary>
    /// <param name="searchDocuments">The subject's documents the search keys on (IdentityDecisionPolicy.SearchDocuments).</param>
    public static IReadOnlyList<RetrievedCandidate> Candidates(ProfileIndex index, ScreenedSubject subject, IReadOnlyCollection<Document> searchDocuments) =>
        index.Candidates(subject.Names, searchDocuments, organisations: subject.IsEntity);

    public static ListSearchSnapshot Of(long listVersion, IEnumerable<RetrievedCandidate> candidates) =>
        new(listVersion, [.. candidates.Select(c => new RetrievedProfile(c.ProfileId, c.ProfileKey, c.MatchedName, c.Route, c.Mode, c.Truncated))]);
}
