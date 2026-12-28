namespace Aml.Infra.Cases.Report.Xlsx;

internal static class ReviewSheetWords
{
    public const string FlowSheet = "填寫流程圖";
    public const string OverviewSheet = "案件總覽";

    public const string Correct = "正確";
    public const string Wrong = "錯誤";
    public const string Omitted = "AI 漏答";
    public const string NotApplicable = "不適用";

    public const string ToMark = "待評分";
    public const string ToCorrect = "待補答案";
    public const string Marked = "完成";
    public const string Unfinished = "待完成";
    public const string Finished = "已完成";
    public const string NothingToMark = "無應評";

    public const string CandidateNote = "智金處先填 AI 結果；驗測人員只填人工修正答案（錯誤／漏答時）及人工判分。";
    public const string Identification = "名單識別／原始資料位置";
    public const string Progress = "評分進度";

    public const string OverviewTitle = "案件總覽｜最後評 P37–P42";
    public const string OverviewNote = "完成所有疑似名單頁後，再核對整案結論及主管可用性。";
    public const string CaseNumber = "案件編號";
    public const string CaseName = "案件名稱";
    public const string ManagerBand = "G｜第 5 項：主管報告可用性（1–5 分）";
    public const string ManagerMark = "主管評分";
    public const string ManagerScale = "1 無法使用｜2 需大幅修正｜3 具參考價值｜4 可供經辦使用｜5 可直接作業";
    public const string ResultsBand = "H｜五項評分結果（完成後才顯示正確率）";
    public const string OverallMeasure = "第4項 全案總結";
    public const string ManagerMeasure = "第5項 報告可用性";
    public const string Feedback = "驗測回饋 (AI做得好、待改進、做不好的地方)";
    public const string CoverageNote = "注意：智金處依案件實際數量調整名單／新聞／來源區塊後，須同步確認本頁彙總涵蓋全部題目。";

    public const string FlowTitle = "KYC Screener PoC｜填寫流程與題號位置";
    public const string FlowNote = "驗測單位只需：看 AI 結果 → 對照原始案件 → 錯誤／漏答填修正答案 → 最右欄選人工判分。";
    public const string FlowQuestions = "一、P01–P42 分布與評分次數";
    public const string FlowDuties = "二、分工與多筆資料處理";
    public const string FlowMarking = "三、人工判分與計分";

    private const string CandidateSheets = "各疑似名單頁", LastSheet = "最右側 案件總覽", OncePerCandidate = "每筆名單 1 次", OncePerCase = "整案 1 次";

    public static IReadOnlyList<string> QuestionHeaders { get; } = ["題號", "評分項目", "AI 產出結果", "人工修正答案", "人工判分"];

    public static IReadOnlyList<string> ResultHeaders { get; } = ["指標", "正確數", "有效評分數", "待完成", "結果"];

    public static IReadOnlyList<string> CandidateMeasures { get; } = ["第1項 欄位查找", "第2項 欄位比對", "第3項 名單判斷"];

    public static IReadOnlyList<string> FlowHeaders { get; } = ["所在工作表", "區塊", "題號", "評分內容", "評分次數"];

    public static IReadOnlyList<IReadOnlyList<string>> FlowBlocks { get; } =
    [
        [CandidateSheets, "A 名單基本資訊", "P01–P09", "疑似名單基本資訊", OncePerCandidate],
        [CandidateSheets, "B 新聞摘要", "P10–P16", "新聞資訊與摘要", "每篇新聞 1 次"],
        [CandidateSheets, "C 引用來源", "P17–P22", "來源正確性與引用核對", "每筆來源 1 次"],
        [CandidateSheets, "D 欄位比對", "P23–P31", "本行客戶與名單比對", OncePerCandidate],
        [CandidateSheets, "E 名單判斷", "P32–P36", "逐筆判斷與依據", OncePerCandidate],
        [LastSheet, "F 全案總結", "P37–P42", "整案分析與結論", OncePerCase],
        [LastSheet, "G 報告可用性", "第 5 項", "主管評估 1–5 分", OncePerCase],
    ];

    public static IReadOnlyList<string> Duties { get; } =
    [
        "• 智金處：依案件資料與 AI 報告，事先建立每筆名單頁、每篇新聞及每筆來源區塊，填入 AI 產出內容。",
        "• 驗測單位：僅核對原始案件資料、選人工判分；錯誤或 AI 漏答才填人工修正答案。",
        "• 每筆名單各一頁；每篇新聞各有 P10–P16；每筆引用來源各有 P17–P22（AI 新增引用亦須評）。",
        "• AI 漏掉整篇應驗新聞：該篇 P10–P16 全部標示「AI 漏答」，各計 0 分。",
        "• AI 應引用而漏掉的來源亦須納入核對；智金處應先補建對應評分區塊。",
        "• 智金處交付前：刪除未使用的示範區塊、按實際數量增減，並檢查案件總覽公式涵蓋全部名單。",
    ];

    public static IReadOnlyList<string> MarkingRules { get; } =
    [
        "• 正確＝1 分，納入分母；錯誤／AI 漏答＝0 分，納入分母，必須填修正答案。",
        "• 不適用＝不計分、不納入分母；未評分仍屬待完成，不能當作不適用。",
        "• 未完成全部應評題目或未補齊修正答案前，不顯示正式正確率。",
        "• P01–P42 為基本評分要點；實際題數隨名單、新聞、引用來源數量增加。",
    ];

    public static string CandidateSheet(int number) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"疑似名單 {number}");

    public static string CandidateTitle(int number) => $"{CandidateSheet(number)}｜AI 報告人工核對";
}
