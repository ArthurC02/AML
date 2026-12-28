using System.ComponentModel;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record RetrievedProfile(
    [property: Description("名單編號（不含 DJ: 前綴）")] ProfileId ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
    [property: Description("找到此名單的姓名（DOCUMENT 時為名單的第一個姓名）")][property: Sensitivity(Sensitivity.Personal)] string MatchedName,
    [property: Description("找到的途徑：DOCUMENT（同一可比對證件）、EXACT_ALIAS（姓名鍵相同）、READING（整個姓名讀音相同）、ORG_STEM（受檢對象是法人：組織記錄的名稱主體相同，去除分支機構與一個公司類型後）、BM25 或 NGRAM（姓名相近，只用於姓名搜尋）或 CASE_TABLE（案件的疑似名單表）")] string Route,
    [property: Description("檢索方式：INDEX_SEARCH（系統搜尋名單資料庫）或 CONTROLLED_SET（案件的疑似名單表）")] RetrievalMode Mode = RetrievalMode.IndexSearch,
    [property: Description("結果未全部列出（姓名搜尋超過 top，或 ORG_STEM 超過 100 筆）時為 true")] bool Truncated = false,
    [property: Description("BM25、NGRAM 的排序分數，只用來排序，不是身分機率；其他途徑沒有分數，省略")] double? Score = null);

public sealed record ListSearchSnapshot(
    [property: Description("搜尋時的名單資料庫版本")] long ListVersion,
    [property: Description("候選名單，依途徑（DOCUMENT、EXACT_ALIAS、READING、ORG_STEM）、姓名、名單鍵排序")] IReadOnlyList<RetrievedProfile> Candidates);
