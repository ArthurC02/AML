using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;

namespace Aml.Core.PartiesAndLists.Retrieval;

public static class RetrievalCodes
{
    private const string Identity = "docs/feature/identity-adjudication.md";

    public static readonly CodeTable Table = new(new Dictionary<Type, string> { [typeof(RetrievalMode)] = "RETRIEVAL_MODE" },
    [
        ("MERGE", "SHARED_DOCUMENT_KEY", "共同證件鍵", "兩筆名單有相同的可比對證件，合併為一組。", "ProfileMerge", Identity + "#profile-level-deduplication"),
        ("MERGE", "RECORDED_SOURCE_LINK", "來源記錄的連結", "來源明載兩筆名單為同一人，合併為一組。", "ProfileMerge", Identity + "#profile-level-deduplication"),
        ("MERGE", "OVERSIZED_GROUP", "合併群組過大", "連結會使超過十筆名單成為一組，不合併；需人工檢視被拒的連結。", "ProfileMerge", Identity + "#reason-code-registry"),
        ("MERGE", "MERGE_GENDER_CONFLICT", "合併群組內性別相反", "連結會合成的一組中，有兩筆名單的性別欄位相反（雙方都有性別）；整組不合併，所有連結列為被拒，附上依鍵順序第一對矛盾的名單，需人工檢視。", "ProfileMerge", Identity + "#profile-level-deduplication"),
        ("MERGE", "MERGE_DOB_CONFLICT", "合併群組內沒有相符的出生日期", "連結會合成的一組中，有兩筆名單都有出生日期，但沒有任何一組在雙方共同精度內相同（年相同，雙方都有月、日時也相同）；不套用身分比對的兩年容許，相差一天也算不符。整組不合併，所有連結列為被拒，附上依鍵順序第一對矛盾的名單，需人工檢視。", "ProfileMerge", Identity + "#profile-level-deduplication"),

        ("RETRIEVAL_ROUTE", "EXACT_ALIAS", "別名完全相符", "正規化後的別名與查詢完全相同；永不截斷。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "BM25", "詞彙檢索", "以 BM25 依詞彙排序。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "NGRAM", "字元 n-gram", "以字元 n-gram Dice 排序。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "READING", "讀音", "以共同的拼音讀音排序；只是檢索路徑，不是相符。", "ProfileIndex.Search", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "DOCUMENT", "同一可比對證件", "名單持有與受檢對象相同的可比對證件（類型、簽發國與號碼）；以名單的第一個姓名列出。", "ProfileIndex.Candidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_ROUTE", "ORG_STEM", "組織名稱主體相同", "受檢對象是法人：組織記錄的名稱主體（去除分支機構與一個公司類型後，至少 4 字）與受檢對象的名稱相同；最多 100 筆。", "ProfileIndex.Candidates", Identity + "#the-list-search-of-a-case"),
        ("RETRIEVAL_ROUTE", "CASE_TABLE", "案件疑似名單表", "取自案件資訊的疑似符合名單表。", "CaseCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "CONTROLLED_SET", "案件疑似名單表", "檢索方式：候選名單取自銀行的案件疑似符合名單表。", "CaseCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "INDEX_SEARCH", "系統搜尋名單資料庫", "檢索方式：系統以受檢對象的姓名與證件搜尋名單資料庫找到的候選名單。", "ProfileIndex.Candidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "SOURCE_JUDGMENT", "法院裁判書", "檢索方式：以受檢對象姓名向公開資料平台查詢到並固定為案件輸入的裁判書上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "SOURCE_PAGE", "案件網址的網頁", "檢索方式：案件以 pageUrls 送來的網址的網頁上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),
        ("RETRIEVAL_MODE", "SOURCE_SEARCH", "網路搜尋找到的網頁", "檢索方式：網路搜尋找到並固定為案件輸入的網頁上的人物或公司。", "DocumentCandidates", Identity + "#retrieval-modes"),

        ("PROBLEM", ProblemCodes.ListChanging, "名單匯入中", "名單資料庫正在匯入，名單搜尋每次讀取都遇到變動（503，附 Retry-After）；不需修改請求，稍後重送。", "ListService.CurrentIndexAsync", Identity + "#the-list-search-of-a-case"),
    ]);
}
