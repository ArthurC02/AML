using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;
using static Aml.Core.SharedKernel.Codes.CodeDocuments;

namespace Aml.Core.PartiesAndLists.Retrieval;

public static class RetrievalCodes
{
    public static readonly CodeTable Table = new(new Dictionary<Type, string> { [typeof(RetrievalMode)] = "RETRIEVAL_MODE" },
    [
        ("RETRIEVAL_ROUTE", "EXACT_ALIAS", "別名完全相符", "正規化後的別名與查詢完全相同；永不截斷。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "BM25", "詞彙檢索", "以 BM25 依詞彙排序。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "NGRAM", "字元 n-gram", "以字元 n-gram Dice 排序。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "READING", "讀音", "以共同的拼音讀音排序；只是檢索路徑，不是相符。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "DOCUMENT", "同一可比對證件", "名單持有與受檢對象相同的可比對證件（類型、簽發國與號碼）；以名單的第一個姓名列出。", "ProfileIndex.Candidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "ORG_STEM", "組織名稱主體相同", "受檢對象是法人：組織記錄的名稱主體（去除分支機構與一個公司類型後，至少 4 字）與受檢對象的名稱相同；最多 100 筆。", "ProfileIndex.Candidates", Identity + "#the-list-search-of-a-case"),
        ("RETRIEVAL_MODE", "SOURCE_JUDGMENT", "法院裁判書", "檢索方式：以受檢對象姓名向公開資料平台查詢到並固定為案件輸入的裁判書上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "SOURCE_PAGE", "案件網址的網頁", "檢索方式：案件以 pageUrls 送來的網址的網頁上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "SOURCE_SEARCH", "網路搜尋找到的網頁", "檢索方式：網路搜尋找到並固定為案件輸入的網頁上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),

        ("PROBLEM", ProblemCodes.ListChanging, "名單匯入中", "名單資料庫正在匯入，名單搜尋每次讀取都遇到變動（503，附 Retry-After）；不需修改請求，稍後重送。", "ListService.CurrentIndexAsync", Identity + "#the-list-search-of-a-case"),
    ]);
}
