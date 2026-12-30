using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Codes;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;

namespace Aml.Core.Cases.Codes;

public static class CodeCatalog
{
    public const string Version = "codes-88";

    private const string Lookup = "docs/feature/external-sources.md#the-judgment-lookup-of-a-case";
    private const string Sources = "docs/feature/external-sources.md";
    private const string Identity = "docs/feature/identity-adjudication.md";
    private const string Watchlist = "docs/feature/watchlist-and-adverse-information.md";
    private const string Screening = "docs/domain/screening-and-sources.md";
    private const string Api = "docs/feature/pipeline-api-and-batch.md";
    private const string Scoring = "docs/feature/scoring-rule.md";
    private const string Workflow = "docs/domain/screening-and-sources.md#order-of-the-sources";
    private const string CaseStates = "docs/domain/case-and-explanation.md#case-states";
    private const string Relevance = "docs/domain/screening-and-sources.md#aml-relevance-of-adverse-news";
    private const string LeaningDoc = "docs/domain/screening-and-sources.md#leaning-of-a-review";

    private static readonly Dictionary<Type, string> Kinds = new()
    {
        [typeof(ReviewPriority)] = "REVIEW_PRIORITY",
        [typeof(Leaning)] = "REVIEW_LEANING",
        [typeof(ScreeningAssessment)] = "SCREENING_RESULT",
        [typeof(ListType)] = "LIST_TYPE",
        [typeof(ConditionStatus)] = "CONDITION_STATUS",
        [typeof(ConditionBasis)] = "CONDITION_BASIS",
        [typeof(SourceKind)] = "SCORE_SOURCE",
        [typeof(LookupRunStatus)] = "LOOKUP_RUN_STATUS",
        [typeof(JudgmentLookupGap)] = "JUDGMENT_LOOKUP_GAP",
        [typeof(Recommendation)] = "RECOMMENDATION",
        [typeof(AmlRelevance)] = "AML_RELEVANCE",
    };

    private static readonly CodeEntry[] Rows =
    [
        ("SCORE", "SCORE_DOB_DAY", "出生日期到日相符", "證據分數（評分規則提案，未核准；只說明證據，不判定）：雙方完整出生日期相符（HIGH），+25。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE", "SCORE_DOB_MONTH", "出生日期到月相符", "證據分數（評分規則提案，未核准；只說明證據，不判定）：出生日期相符到月（MEDIUM），+15；新聞所載完整出生日期相符另以 NEWS_BIRTH_DATE_AGREES 計，乘來源可信度。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE", "SCORE_DOB_YEAR", "出生年相符", "證據分數（評分規則提案，未核准；只說明證據，不判定）：出生日期只相符到年（LOW），+8。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE", "SCORE_ASSOCIATION", "任職或關係相符", "證據分數（評分規則提案，未核准；只說明證據，不判定）：任職、關聯公司或明確的關係人在雙方相符，每個證據群組 +15。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE", "SCORE_OTHER_IDENTIFIER", "其他識別碼相符", "證據分數（評分規則提案，未核准；只說明證據，不判定）：非證件的識別碼號碼相同，+5。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE", "SCORE_HELD_PENDING_VALIDATION", "硬衝突待驗證或已降級", "證據分數（評分規則提案，未核准；只說明證據，不判定）：此組合有一項硬衝突，但其規則待驗證或經來源品質降級（SOURCE_QUALITY_DOWNGRADE），所以未排除此人；告訴讀者這項衝突仍在，與硬衝突代碼一起列出，分數不抵銷它。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_PROFILE_CONFLICT", "名單證件不一致註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單本身的證件與客戶不一致（待驗證規則，第三階段第 1 列）；告訴讀者其他項目的分數不抵銷此不一致。出生日期衝突是已驗證的否決，不在此列。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_GENDER_CONFLICT", "性別不符註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：附加新聞所載性別與客戶不同，或名單性別不符（GENDER_CONFLICT）因來源品質降級而未排除；告訴讀者其他項目的分數不抵銷此差異。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT", "名單附註出生日期不符註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單英文附註為名單人物所載的出生日期與受檢對象相差超過 2 年（NOTES_BIRTH_DATE_CONFLICT）；告訴讀者此差異沒有分數項目，總分看不出它。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING", "死亡日期早於開戶日期註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單死亡日期早於客戶開戶日期（DEATH_BEFORE_ACCOUNT_OPENING）；告訴讀者此事實沒有分數項目，總分看不出它。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN", "出生年恰差紀年換算年數註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單完整出生日期與受檢對象月日相同、出生年恰相差 11 年（DOB_CALENDAR_YEAR_PATTERN）；告訴讀者出生日期為 0 分是因為無法判定，不是相符也不是不符。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_NATIVE_NAME_CONFLICT", "中文姓名不同註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：羅馬拼音姓名相符而中文姓名不同（NATIVE_NAME_CONFLICT，-15），且沒有相符的證件；告訴讀者其他項目的分數不抵銷此差異。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CAPPED_ENTITY_RECORD", "非自然人記錄註記", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單記錄不是自然人；此註記標示記錄類型：在有實體 Golden Case 之前，這些分數未經驗證。有效登記號碼相同時由其本身的規則判定同一實體（DIRECT_ENTITY_IDENTIFIER_MATCH），不因分數或此註記。此註記不改變任何結果。", "ScoringRule.Identity", Scoring + "#identity-score"),
        ("SCORE", "SCORE_CONDITION_BASIS", "名單條件依據分數", "證據分數（評分規則提案，未核准；只說明證據，不判定）：名單條件依旗標或類別對應為 HIT 時 100、NOT_HIT 時 0，乘來源可信度。", "ScoringRule.Condition", Scoring + "#condition-score"),
        ("SCORE", "SCORE_CONDITION_STAGE", "來源人物法律階段分數", "證據分數（評分規則提案，未核准；只說明證據，不判定）：網頁或判決中人物的法律階段分數（CONVICTED 100、WANTED 90、INDICTED 80、ALLEGED 50、ACQUITTED 或 DISMISSED 10、非嫌疑人 0），乘來源可信度。", "ScoringRule.Condition", Scoring + "#condition-score"),
        ("SCORE", "SCORE_CONDITION_STAGE_UNKNOWN", "法律階段未知，條件 UNKNOWN", "證據分數（評分規則提案，未核准；只說明證據，不判定）：來源人物的法律階段為 UNKNOWN（讀取者不一致或模型回答缺值），或網頁所列公司的階段未讀（DOCUMENT_FIRM_STAGE_NOT_READ），條件依規則為 UNKNOWN，不計分、不會降為 NOT_HIT。", "ScoringRule.Condition", Scoring + "#condition-score"),
        ("SCORE_SOURCE", "OFFICIAL_LIST", "名單", "證據分數的來源種類：值來自名單記錄本身（Profile 欄位），可信度 1.0。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("SCORE_SOURCE", "ALLOWLISTED_NEWS", "新聞", "證據分數的來源種類：值來自來源文件（附加新聞、收到的網頁或查詢到的裁判書），可信度 0.6；附加新聞未記錄它是新聞稿或判決，一律以此計。", "ScoringRule.Identity", Scoring + "#proposal-table"),
        ("PAIR_REASON", "SOURCE_CONDITION_UNKNOWN", "名單條件未知", "名單條件無法確定（UNKNOWN）；身分 NO_MATCH 時為 NO_HIT（各名單類型皆同），否則為 REVIEW。", "AssessmentPolicy.Assess", Api + "#combination-matrix"),
        ("PAIR_REASON", "ATTACHED_NEWS_DISAGREES_WITH_PROFILE", "附加新聞與名單記錄不一致", "附加新聞在名單人物姓名旁所載的出生日期或性別與客戶不同，而名單本身的欄位與客戶相符：兩個來源互相不一致，新聞可能不是這位名單人物的。身分判斷不變；PROBABLE_MATCH 的複核優先序由 HIGH 降為 NORMAL（Sanction 仍為 HIGH）。", "AssessmentPolicy.Assess", Identity + "#birth-date-and-gender-stated-in-a-source"),
        ("PAIR_REASON", AssessmentPolicy.ReviewLeansNoMatch, "傾向不符合", $"對外結果為待審核（REVIEW）、寫成「{ResultLabels.ReviewLeaningNoMatch}」的組合：身分判斷為 REVIEW 並帶 EVIDENCE_AGAINST_WITHOUT_SUPPORT（有不利事實且無支持），且至少一項名單條件為 HIT 或 UNKNOWN、每一項這樣的條件都是負面新聞。結果仍為待審核，不是判定，不計入已判定率；複核優先序與 Case 結果不變，仍由人員複核。PROBABLE_MATCH、沒有可比對的事實，或有 Sanction、PEP、RCA 等其他名單類型的條件時，不帶此碼。只由規則給出，證據分數不給。", "AssessmentPolicy.Assess", LeaningDoc),
        ("PAIR_REASON", AssessmentPolicy.ReviewLeansMatch, "傾向符合", $"對外結果為待審核（REVIEW）、寫成「{ResultLabels.ReviewLeaningMatch}」的組合：身分判斷為 PROBABLE_MATCH，憑唯一識別碼或強力佐證（第三階段第 2、3 列，含實體識別碼相符），且沒有阻擋自動 MATCH 的強烈反證，至少一項名單條件為 HIT 或 UNKNOWN（第 4 列只在可得精度內一致，不算；各名單類型皆同）。身分已為 MATCH 而名單條件 UNKNOWN 時不帶此碼：身分已判定，未定的是條件。結果仍為待審核，不是判定，不計入已判定率；複核優先序與 Case 結果不變，仍由人員複核。只由規則給出，證據分數不給。", "AssessmentPolicy.Assess", LeaningDoc),
        ("PAIR_REASON", AssessmentPolicy.SubjectKeyDataMissing, "資料不足", "待審核（REVIEW）且身分未判定的自然人組合：出生日期、證件、性別、國籍至少一項名單載有可比對的值，而受檢對象未提供或無法使用；缺哪幾項寫在摘要的關鍵證據。中性標示：不表示是或不是同一人，不改變結果、傾向與複核優先序。名單也沒有的欄位不計；法人與非自然人記錄不帶此碼。", "AssessmentPolicy.Assess", "docs/domain/screening-and-sources.md#insufficient-data-of-a-review"),

        ("DISPOSITION", "ART22_FOREIGN_PEP_PRESUMPTION", "第 22 條①：外國 PEP 推定", "依第 22 條第 1 款推定；身分判斷不變。", "DispositionPolicy.Recommend", Screening + "#article-22-1-foreign-pep-presumption"),
        ("DISPOSITION", "ART22_ADVERSE_UNRELATED", "第 22 條②：負面新聞與洗錢無關", "依第 22 條第 2 款，ADVERSE_MEDIA 條件不採計。", "DispositionPolicy.Recommend", Screening + "#article-22-2-adverse-news-unrelated-to-mltfpf"),
        ("DISPOSITION", "ART22_IDENTITY_NO_MATCH", "第 22 條：身分不符", "預設：身分 NO_MATCH，建議 NOT_ON_LIST。", "DispositionPolicy.Recommend", Screening + "#default"),
        ("DISPOSITION", "ART22_IDENTITY_MATCH", "第 22 條：身分相符且條件成立", "預設：身分 MATCH 且至少一項採計條件為 HIT，建議 ON_LIST；不套用第 22 條第 1 款。", "DispositionPolicy.Recommend", Screening + "#default"),
        ("DISPOSITION", "ART22_NO_CONDITION_HIT", "第 22 條：身分相符但無採計條件成立", "預設：身分 MATCH 且每項採計條件皆為 NOT_HIT，建議 NOT_ON_LIST。", "DispositionPolicy.Recommend", Screening + "#default"),
        ("DISPOSITION", "ART22_NOT_DETERMINED", "第 22 條③：無法判定", "依第 22 條第 3 款不給建議，列出待查核事項。", "DispositionPolicy.Recommend", Screening + "#article-22-3-cannot-be-determined"),
        ("DISPOSITION", "ART22_RULING_20261014_MAY_APPLY", "2026-10-14 函釋可能適用", "標示函釋可能適用；系統不套用。", "DispositionPolicy.Recommend", Screening + "#the-2026-10-14-ruling"),
        ("PENDING_VERIFICATION", "CONFIRM_NATIONALITY", "確認國籍", "需確認受檢對象國籍。", "DispositionPolicy.Recommend", Screening + "#article-22-1-foreign-pep-presumption"),
        ("PENDING_VERIFICATION", "EMPLOYMENT_RELEVANCE", "職業關聯", "需確認職業或雇主與名單內容的關聯。", "DispositionPolicy.Recommend", Screening + "#verifications"),
        ("PENDING_VERIFICATION", "REGION_RELEVANCE", "地區關聯", "需確認地區與名單內容的關聯。", "DispositionPolicy.Recommend", Screening + "#verifications"),
        ("PENDING_VERIFICATION", "IDENTITY_CHECK", "身分查核", "需以其他資料查核是否為同一人。", "DispositionPolicy.Recommend", Screening + "#verifications"),
        ("PENDING_VERIFICATION", "JUDGMENT_PARTY_IDENTITY", "判決當事人身分", "需查核判決書當事人是否為受檢對象。", "DispositionPolicy.Recommend", Screening + "#verifications"),
        ("PENDING_VERIFICATION", "FORMER_PEP_INFLUENCE", "前 PEP 影響力", "需評估卸任 PEP 是否仍有影響力。", "DispositionPolicy.Recommend", Screening + "#verifications"),

        ("CONDITION_REASON", "FLAG_UNPARSEABLE", "旗標無法讀取", "名單旗標值無法讀取，條件為 UNKNOWN。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", "FLAG_CATEGORY_CONFLICT", "旗標與類別矛盾", "旗標與名單類別矛盾並記錄。一般以旗標為準；但黑名單＝NO 不排除制裁類別，也不排除載明制裁、且狀態未表明已失效（如 Delisted、已除名）的官方名單紀錄；Is RCA? = NO 不排除 RCA 類別，這些條件為 UNKNOWN，待複核。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", "BLACKLIST_TYPE_UNDECIDED", "黑名單類型未定", "黑名單＝YES，但來源欄位無法決定名單類型。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", "IS_RCA_FLAG", "RCA 旗標", "RCA 條件來自 Is RCA? = YES。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", SourceConditions.DocumentPersonNotSuspect, "來源文件人物不是嫌疑人", "規則在收到網頁或裁判書中此人姓名前讀出被害人或公務人員的身分詞（被害人、告訴人、檢察官、法官等），且沒有讀出嫌疑人的身分詞，也沒有讀出有罪判決；ADVERSE_MEDIA 條件為 NOT_HIT。證人不算（共同被告作證時也寫作證人，量測所見），依讀出的法律階段決定。新聞模型讀出的身分不採用（量測不可靠）。", "SourceConditions.FromDocument", Sources + "#common-path"),
        ("CONDITION_REASON", SourceConditions.DocumentRoleAgainstConviction, "身分詞與有罪判決矛盾", "規則在收到網頁或裁判書中讀出此人是被害人或公務人員（檢察官、法官、律師等），同一份文件卻也讀出此人的有罪判決（例如律師本人遭判刑）；ADVERSE_MEDIA 條件為 UNKNOWN，待複核閱讀原文，確認遭判刑的是否為此人。", "SourceConditions.FromDocument", Sources + "#matched-against-the-customer"),
        ("CONDITION_REASON", SourceConditions.DocumentStageNotRead, "來源文件未讀出法律階段", "收到網頁或裁判書沒有讀出此人的法律階段，也沒有讀出被害人或公務人員的身分詞（證人亦同）；ADVERSE_MEDIA 條件為 UNKNOWN，待複核閱讀原文。", "SourceConditions.FromDocument", Sources + "#common-path"),
        ("CONDITION_REASON", SourceConditions.PageAssessedNotNegative, "來源文件判斷為非負面", "收到網頁或裁判書的判斷層級為 NOT_NEGATIVE；所列公司的 ADVERSE_MEDIA 條件為 NOT_HIT（防護規則：依判斷的規則，非負面文件沒有當事人）。", "SourceConditions.FromPageAssessment", Sources + "#a-firm-named-on-a-received-page"),
        ("CONDITION_REASON", SourceConditions.DocumentFirmStageNotRead, "來源文件公司未讀法律階段", "收到網頁或裁判書判斷為負面，所列公司的程序階段沒有讀取，模型列出的當事人也只是候選、不是此事件屬於此公司的證據；ADVERSE_MEDIA 條件為 UNKNOWN，待複核閱讀原文。不會是 HIT。", "SourceConditions.FromPageAssessment", Sources + "#a-firm-named-on-a-received-page"),
        ("CONDITION_REASON", "UNMAPPED_CATEGORY", "未對應的類別", "名單類別沒有對應的名單類型，或名單沒有類別也沒有其他可判定名單條件的資料（只有 Is RCA? = NO 亦同）；UNKNOWN，待複核。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", SourceConditions.OfficialListEntryNotActive, "官方名單紀錄非有效", "官方名單紀錄載有狀態且不是 Active（例如已除名）；OTHER_OFFICIAL_LIST 條件不因此為 HIT：依類別或黑名單＝YES 時為 UNKNOWN，待複核；黑名單＝NO 時為 NOT_HIT，仍標示此碼。", "SourceConditions.Determine", Screening + "#flags-and-category"),
        ("CONDITION_REASON", "SANCTION_MEASURE_NOT_CONFIRMED", "制裁措施未確認", "制裁名單未確認現行措施；條件為 UNKNOWN，但黑名單旗標為否且名單狀態表示措施已不再有效（例如已除名）時為 NOT_HIT。", "SourceConditions.Determine", Screening + "#sanction-condition"),
        ("CONDITION_REASON", "RCA_OUTSIDE_STATUTORY_SCOPE", "RCA 超出法定範圍", "關係不在法定 RCA 範圍內。", "SourceConditions.Determine", Watchlist + "#rca-relationship-scope"),
        ("PEP_TYPE", "PEP_FAMILY", "PEP 家屬", "名單類別表明為 PEP 的家庭成員。", "PepScope.PepType", Screening + "#pep-and-rca-condition"),
        ("PEP_TYPE", "PEP_CLOSE_ASSOCIATE", "PEP 密切關係人", "名單類別表明為 PEP 的密切關係人。", "PepScope.PepType", Screening + "#pep-and-rca-condition"),
        ("PEP_TYPE", "RCA_UNCONFIRMED", "RCA 關係未確認", "RCA 名單，但關係類型未說明，或所載家庭關係超出法定範圍。", "PepScope.PepType", Screening + "#pep-and-rca-condition"),
        ("PEP_TYPE", "FORMER_PEP", "卸任 PEP", "名單子類別標示 Former／Inactive，或 PEP 本人所有記錄的職務都已結束。", "PepScope.PepType", Watchlist + "#former-pep"),

        ("SOURCE_USE", "PROFILE_RECORD", "名單記錄來源", "名單本身引用的來源。", "ExplainedPair.Sources", Api + "#explanation-contents"),
        ("SOURCE_USE", "LEGAL_STAGE", "決定法律階段", "附加新聞決定了 ADVERSE_MEDIA 條件的法律階段。", "ExplainedPair.Sources", Api + "#explanation-contents"),
        ("SOURCE_USE", "CONTEXT", "背景資料", "附加新聞僅作為背景。", "ExplainedPair.Sources", Api + "#explanation-contents"),
        ("REVIEW_PRIORITY", "HIGH", "高", "複核優先序：最先複核，例如 PROBABLE_MATCH，或名單條件為 HIT 或 UNKNOWN 的 Sanction。", "AssessmentPolicy.Assess", Api + "#explanation-contents"),
        ("REVIEW_PRIORITY", "NORMAL", "一般", "複核優先序：其次複核，例如只有部分佐證（第三階段第 5 列），或附加新聞與名單記錄不一致的 PROBABLE_MATCH。", "AssessmentPolicy.Assess", Api + "#explanation-contents"),
        ("REVIEW_PRIORITY", "LOW", "低", "複核優先序：最後複核，其餘待審核的組合。", "AssessmentPolicy.Assess", Api + "#explanation-contents"),
        ("REVIEW_LEANING", "NONE", "無傾向", "待審核組合的傾向：沒有傾向，或結果不是待審核（REVIEW）。", "AssessmentPolicy.Assess", LeaningDoc),
        ("REVIEW_LEANING", "TOWARD_NO_MATCH", ResultLabels.ReviewLeaningNoMatch, $"待審核組合傾向不符合（{AssessmentPolicy.ReviewLeansNoMatch}）；結果仍為 REVIEW。", "AssessmentPolicy.Assess", LeaningDoc),
        ("REVIEW_LEANING", "TOWARD_MATCH", ResultLabels.ReviewLeaningMatch, $"待審核組合傾向符合（{AssessmentPolicy.ReviewLeansMatch}）；結果仍為 REVIEW。", "AssessmentPolicy.Assess", LeaningDoc),
        ("RECOMMENDATION", "ON_LIST", "列為名單對象", "第 22 條建議（僅供參考）：將受檢對象列為名單對象。", "DispositionPolicy.Recommend", Screening + "#default"),
        ("RECOMMENDATION", "NOT_ON_LIST", "不列為名單對象", "第 22 條建議（僅供參考）：不將受檢對象列為名單對象。", "DispositionPolicy.Recommend", Screening + "#default"),
        ("PAIR_CHANGE", "ADDED", "新增", "與前一個生效 revision 相比，新增此名單組合；變更後為其結果。", "RevisionChanges.Compare", Api + "#explanation-contents"),
        ("PAIR_CHANGE", "REMOVED", "移除", "與前一個生效 revision 相比，此名單組合已不在；變更前為其結果。這次無法評估的名單不列入。", "RevisionChanges.Compare", Api + "#explanation-contents"),
        ("PAIR_CHANGE", "RESULT_CHANGED", "結果變更", "此名單組合的對外結果改變；變更前後為結果代碼。", "RevisionChanges.Compare", Api + "#explanation-contents"),
        ("PAIR_CHANGE", "IDENTITY_CHANGED", "身分判定變更", "此名單組合的身分判斷改變；變更前後為身分判斷代碼。", "RevisionChanges.Compare", Api + "#explanation-contents"),
        ("PAIR_CHANGE", "REASONS_CHANGED", "理由變更", "此名單組合的理由碼改變；變更前後為以逗號連接的理由碼。", "RevisionChanges.Compare", Api + "#explanation-contents"),
        ("CASE_STATUS", "OPEN", "開啟", "案件已建立，尚無被採用的分析。", "CaseRecord.Opened", CaseStates),
        ("CASE_STATUS", "IN_REVIEW", "審查中", "生效結果至少有一個結果為 REVIEW 或 HIT 的組合，或有 NO_HIT 不是依可自動排除的規則判定。", "CaseRecord.Accept", CaseStates),
        ("CASE_STATUS", "CLOSED", "已結案", "生效結果沒有 REVIEW 或 HIT 的組合，且每個 NO_HIT 都依已驗證的硬衝突規則或比對權重的 NO_MATCH 判定；案件網址有網頁未讀入時仍可結案，未讀入的頁數另行列出。", "CaseRecord.Accept", CaseStates),
        ("AML_RELEVANCE", "UNRELATED", "無關", "負面新聞條件所載的具體行為與洗錢資恐無關；可依第 22 條第 2 款不採計。", "SourceConditions.Relevance", Relevance),
        ("AML_RELEVANCE", "UNCERTAIN", "無法判定", "負面新聞條件與洗錢資恐的關聯無法判定，不憑罪名關鍵詞推定。", "SourceConditions.Relevance", Relevance),

        ("PROBLEM", "UNSUPPORTED_FILE", "不支援的檔案", "只接受 .txt、.html、.htm，每檔 5 MB 以內。", "Uploads", Api + "#errors"),
        ("PROBLEM", "INPUT_INCOMPLETE", "輸入檔不完整", "缺少必要檔案：恰好一份案件資訊，以及受檢對象自己的背景資料檔。缺名單檔不是錯誤（該名單為 NOT_EVALUATED）。", "TxtCaseReader.RequiredFileProblem", Api + "#errors"),
        ("PROBLEM", "INPUT_UNREADABLE", "輸入檔無法讀取", "檔案不是預期的匯出版面；errors[] 指出檔案、表格與問題。", "TxtCaseReader", Api + "#errors"),
        ("LIST_TYPE", "SANCTION", "制裁", "制裁名單。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "PEP", "重要政治性職務人士", "PEP 名單。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "RCA", "PEP 之家屬或密切關係人", "RCA：PEP 的家屬或密切關係人。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "SIE", "國營或公股事業", "國營或政府投資事業。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "OFFICIAL_WANTED_LIST", "官方通緝名單", "官方通緝名單；通緝不是判決。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "OTHER_OFFICIAL_LIST", "其他官方名單", "其他官方名單；現行通緝名單由 SourceConditions.Shape 改為 OFFICIAL_WANTED_LIST。", "SourceConditions.Determine", Screening + "#list-types"),
        ("LIST_TYPE", "ADVERSE_MEDIA", "負面新聞", "負面新聞類名單。", "SourceConditions.Determine", Screening + "#list-types"),
        ("CONDITION_STATUS", "HIT", $"條件成立／{ResultLabels.Of(ScreeningAssessment.Hit)}",
            $"作為名單條件狀態：名單條件成立。作為 pairResult 或 caseResult：{ResultLabels.Of(ScreeningAssessment.Hit)}，條件成立且身分為 MATCH。", "AssessmentPolicy.Combine", Api + "#result-labels"),
        ("SCREENING_RESULT", "NO_HIT", ResultLabels.Of(ScreeningAssessment.NoHit), "pairResult 或 caseResult：身分為 NO_MATCH，條件成立或未知；沒有候選名單的案件亦同。與 NOT_APPLICABLE 同一用語，以代碼區分：此處是身分不符（或沒有候選名單），NOT_APPLICABLE 是條件不成立。", "AssessmentPolicy.Combine", Api + "#result-labels"),
        ("SCREENING_RESULT", "REVIEW", ResultLabels.Of(ScreeningAssessment.Review),
            "pairResult 或 caseResult：未作成結論，由人員審核（含內部的 PROBABLE_MATCH）。", "AssessmentPolicy.Combine", Api + "#result-labels"),
        ("SCREENING_RESULT", "NOT_APPLICABLE", ResultLabels.Of(ScreeningAssessment.NotApplicable), "pairResult 或 caseResult：名單條件不成立，不論身分判斷。與 NO_HIT 同一用語，以代碼區分：NO_HIT 是身分不符，此處是條件不成立。", "AssessmentPolicy.Combine", Api + "#result-labels"),
        ("SCREENING_RESULT", "NOT_EVALUATED", ResultLabels.Of(ScreeningAssessment.NotEvaluated), "caseResult：分析不完整（有無法評估的名單，或疑似名單表有無法讀取的列），不成為生效結果。", "CaseAnalysis.CaseResult", Api + "#case-level-result"),
        ("CONDITION_STATUS", "NOT_HIT", "條件不成立", "名單條件不成立。", "SourceConditions.Determine", Watchlist + "#list-type-determination"),
        ("CONDITION_STATUS", "UNKNOWN", "未知", "名單類型、條件狀態、法律階段，或讀文件的新聞模型是否為目前版本，無法確定（listType、status、legalStage、newsModelStanding 共用此代碼）。", "SourceConditions.Determine", Watchlist + "#list-type-determination"),
        ("CONDITION_BASIS", "FLAG", "依旗標", "條件由名單旗標決定。", "SourceConditions.Determine", Watchlist + "#list-type-determination"),
        ("CONDITION_BASIS", "CATEGORY_MAPPING", "依類別對照", "條件由名單類別對照決定。", "SourceConditions.Determine", Watchlist + "#list-type-determination"),
        ("CONDITION_BASIS", "UNMAPPED", "未對照", "類別沒有對照，條件為 UNKNOWN。", "SourceConditions.Determine", Watchlist + "#list-type-determination"),
        ("CONDITION_BASIS", "DOCUMENT_READING", "依來源文件讀取", "收到網頁或裁判書中此人的條件：法律階段，與規則讀出的身分詞。網頁的階段在分析案件時讀取，設定模型時投票；裁判書的階段是讀取文件時規則所讀。", "SourceConditions.FromDocument", Sources + "#common-path"),
        ("CONDITION_BASIS", "PAGE_ASSESSMENT", "依來源文件判斷", "收到網頁或裁判書所列公司的條件：依該文件判斷的層級以固定規則決定（NOT_NEGATIVE 為 NOT_HIT，其他為 UNKNOWN），不讀法律階段。", "SourceConditions.FromPageAssessment", Sources + "#a-firm-named-on-a-received-page"),

        ("JOB_ERROR", "INVALID_INPUT", "輸入不可用", "送來的檔案加上名單搜尋找到的名單後無法讀取；案件繼續（resume）會同樣失敗。修正檔案後以 POST /api/v1/cases/{caseId}/analyses 重新送出。", "CaseAnalysisJob", Api + "#durable-batch-execution"),
        ("JOB_ERROR", ProblemCodes.ListChanging, "名單匯入中", "ANALYZE_CASE 工作的名單搜尋每次讀取都遇到名單資料庫變動；退避後再讀，本次不計入嘗試，不進入 DEAD_LETTER。", "CaseAnalysisJob", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "INVALID_PAYLOAD", "工作內容無法讀取", "無法解析的 JSON 或缺欄位；立即進入 DEAD_LETTER，重跑會同樣失敗。", "JobPayload.Read", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "JOB_NOT_ON_THIS_HOST", "此主機不執行此工作類型", "主機沒有執行此工作類型的服務：設定 Platform:Url 的銀行主機不執行 FETCH_PAGE（切換前留在工作表中的網頁工作，網頁改由平台讀取），平台主機只執行 FETCH_PAGE；立即進入 DEAD_LETTER，在此主機重跑會同樣失敗。", "JobDispatcher", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "TIMEOUT", "逾時", "工作超過 Batch:Timeout，不寫入 revision；依重試預算重試。", "JobDispatcher", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "STAGE_NO_ANSWER", "模型回答缺值", "已設定的法律階段模型在 HIT 或 UNKNOWN 條件上有回答缺值（STAGE_READER_NO_ANSWER），或 FETCH_PAGE 工作中網頁判斷的模型回答缺值（UNANSWERED）；不寫入 revision 或網頁結果，依重試預算重試。最後一次嘗試照常寫入（該警示階段為 UNKNOWN 並帶 STAGE_READER_NO_ANSWER；網頁判斷為 UNANSWERED），工作成功，不進入 DEAD_LETTER。", "StageAnswerMissingException", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "INPUT_SUPERSEDED", "輸入已被較新 revision 取代", "工作寫入 revision 前，同一案件的另一個工作已寫入較新的 revision（可能帶較新的輸入），本次不寫入 revision；退避後以最新 revision 重跑，本次不計入嘗試，不進入 DEAD_LETTER。", "CaseDocumentReanalysis", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "SEARCH_DOCUMENTS_PENDING", "搜尋找到的網頁仍在讀取", "SEARCH_WEB 工作保留的網頁仍為 PENDING（由各自的 FETCH_PAGE 工作讀取）；退避（Batch:RetryDelay）後再看，本次不計入嘗試，不進入 DEAD_LETTER。", "HeldDocuments.SettleAsync", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "CASE_DOCUMENTS_PENDING", "案件網址的網頁仍在讀取", "PIN_CASE_DOCUMENTS 工作等待的案件網址（pageUrls）網頁仍為 PENDING（由各自的 FETCH_PAGE 工作讀取），且未超過 CaseDocuments:MaxWaitMinutes；退避（Batch:RetryDelay）後再看，本次不計入嘗試，不進入 DEAD_LETTER。", "CaseDocumentsService", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "DOCUMENT_NOT_WRITTEN", "文件尚未寫入", "雲端平台的文件工作在送出方寫入文件之前就執行（送出方停頓超過數分鐘，掃描先補建了工作）；依佇列的重試再看，一週後仍無文件則刪除其標記。", "DocumentWork", "docs/plan/cloud-platform.md#state"),
        ("JOB_ERROR", "EXCEPTION", "未預期的例外", "EXCEPTION:<例外型別>，例如資料庫錯誤；依重試預算重試，預算用盡後修正原因，再繼續案件（resume）。", "JobDispatcher", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "LEASE_EXPIRED", "租約逾期", "工作者中途停止，租約到期後工作回到佇列；預算用盡則進入 DEAD_LETTER。", "JobStore.ReclaimExpiredAsync", Api + "#durable-batch-execution"),
        ("JOB_ERROR", "RELEASE_LIMIT", "停機中斷過多", "主機停機時中斷超過 Batch:MaxReleases 次後，每次中斷都計入嘗試；預算用盡則進入 DEAD_LETTER。確認工作為何拖住停機後，再繼續案件（resume）。", "JobStore.ReleaseAsync", Api + "#durable-batch-execution"),
        ("JOB_TYPE", "ANALYZE_CASE", "分析案件", "以送來的檔案分析案件：第一次、重新分析，或繼續案件（resume，以最新輸入）；銀行主機執行。", "CaseAnalysisJob", Api + "#durable-batch-execution"),
        ("JOB_TYPE", "ADVANCE_CASE", "推進案件流程", "revision 仍有待審的組合時，依序啟動下一個來源：先查詢裁判書，再網路搜尋；銀行主機執行。", "CaseAdvanceJob", Workflow),
        ("CASE_STEP", "READ_NEWS", "讀取新聞", "仍有新聞網頁在讀取，或公開資料平台尚未判讀新聞；讀完後寫入新的 revision。", "CaseWorkflow.StepAfter", Workflow),
        ("CASE_STEP", "LOOK_UP_JUDGMENTS", "查詢裁判書", "名單與新聞未能判定每一筆，接著查詢裁判書。", "CaseWorkflow.StepAfter", Workflow),
        ("CASE_STEP", "SEARCH_WEB", "網路搜尋", "名單、新聞與裁判書未能判定每一筆，最後執行網路搜尋。", "CaseWorkflow.StepAfter", Workflow),
        ("CASE_STEP", "DECIDED", "已判定", "沒有待審的組合，不再讀取後面的來源。", "CaseWorkflow.StepAfter", Workflow),
        ("CASE_STEP", "LEFT_TO_REVIEWER", "交審查人員", "仍有待審或無法評估的組合，而系統沒有會自動讀取的下一個來源，由審查人員判斷。", "CaseWorkflow.StepAfter", Workflow),
        ("PROGRESS_STATE", "RUNNING", "處理中", "案件仍有未完成的工作：分析、讀取下一個來源或寫入新的 revision；結果尚非最終。", "CaseProgress.Of", Workflow),
        ("PROGRESS_STATE", "FINISHED", "處理完畢", "系統不會再自動讀取任何來源：每筆都已判定、交審查人員，或工作失敗（原因見 problem）；未查完的來源見 notChecked。", "CaseProgress.Of", Workflow),
        ("CASE_SOURCE", "ADVERSE_NEWS", "負面新聞", "案件網址的網頁與附加新聞。", "CaseProgress.Of", Workflow),
        ("CASE_SOURCE", "JUDGMENTS", "裁判書", "案件的裁判書查詢。", "CaseProgress.Of", Workflow),
        ("CASE_SOURCE", "WEB_SEARCH", "網路搜尋", "案件的網頁搜尋。", "CaseProgress.Of", Workflow),
        ("SOURCE_GAP", "SOURCE_NOT_CONFIGURED", "未設定此來源", "仍有待審的組合，而本主機沒有設定此來源（Platform:Url 或 Search:Provider）；不表示查無資料。", "CaseProgress.Of", Workflow),
        ("SOURCE_GAP", "EARLIER_SOURCE_FAILED", "前一個來源的工作失敗", "仍有待審的組合，而前一個步驟的工作失敗，流程沒有進行到此來源；以 POST /api/v1/cases/{caseId}/resume 繼續；不表示查無資料。", "CaseProgress.Of", Workflow),
        ("JOB_TYPE", "PIN_CASE_DOCUMENTS", "固定案件網址的網頁", "等待案件網址（pageUrls）的網頁讀完後固定於案件輸入檔並重新分析；公開資料平台無法使用而尚未送出的網址與尚未判讀的新聞，也由此工作在平台恢復後讀取。銀行主機執行。", "CaseDocumentsService", Api + "#durable-batch-execution"),
        ("JOB_TYPE", "FETCH_PAGE", "讀取網頁", "抓取並讀取一個收到的網址；設定 Platform:Url 時由公開資料平台執行。", "PageFetcher", Api + "#durable-batch-execution"),
        ("JOB_TYPE", "LOOK_UP_JUDGMENTS", "查詢裁判書", "以受檢對象的姓名寫法向公開資料平台查詢一次裁判書，固定找到的裁判書並重新分析；銀行主機執行。", "CaseLookupJob", Api + "#durable-batch-execution"),
        ("JOB_TYPE", "SEARCH_WEB", "網路搜尋", "以受檢對象的姓名寫法執行一次案件的網路搜尋。", "CaseSearchJob", Api + "#durable-batch-execution"),
        ("PROFILE_ORIGIN", "LIST_DATABASE", "名單庫", "沿革中名單的來源：內容與名單庫某一版相同，並記錄該版本。", "ProfileLineage", "docs/domain/case-and-explanation.md#lineage"),
        ("PROFILE_ORIGIN", "CASE_FILES", "案件檔", "沿革中名單的來源：只來自案件檔，名單庫沒有相同內容的版本。", "ProfileLineage", "docs/domain/case-and-explanation.md#lineage"),
        ("PARTY_RELATIONSHIP_SIDE", "SUBJECT", "銀行資料", "關係人記載於銀行的受檢對象資料。", "ExplanationBuilder", Api + "#explanation-contents"),
        ("PARTY_RELATIONSHIP_SIDE", "PROFILE", "名單", "關係人記載於名單。", "ExplanationBuilder", Api + "#explanation-contents"),
        ("LOOKUP_RUN_STATUS", "QUEUED", "排隊中", "裁判書查詢工作已排入，尚未執行。", "CaseLookupJob", Lookup),
        ("LOOKUP_RUN_STATUS", "COMPLETED", "已查詢", "已向公開資料平台查詢並讀完各頁；是否完整見 result.complete。", "CaseLookupJob", Lookup),
        ("LOOKUP_RUN_STATUS", "NOT_SUPPORTED", "不支援", "受檢對象是法人，尚不支援查詢；未送出查詢，不表示查無裁判書。", "CaseLookupJob", Lookup),
        ("LOOKUP_RUN_STATUS", "FAILED", "失敗", "查詢工作進入 DEAD_LETTER，problem 為其錯誤碼；案件繼續（resume）時另開新的查詢。", "JudgmentLookupStore", Lookup),
        ("JUDGMENT_LOOKUP_GAP", "SUBJECT_KIND_NOT_SUPPORTED", "受檢對象是法人，尚不支援查詢", "公開資料平台尚不查詢法人，未送出查詢；不得視為查無裁判書。", "CaseLookupJob", Lookup),
        ("JUDGMENT_LOOKUP_GAP", "PLATFORM_NOT_ANSWERING", "公開資料平台未回應", "等待時限（CaseWorkflow:MaxWaitHours）到時公開資料平台仍無法使用，裁判書未查詢；案件繼續下一個來源，平台恢復後以 POST /api/v1/cases/{caseId}/resume 再查詢一次。", "CaseLookupJob", Lookup),
        ("JUDGMENT_LOOKUP_GAP", "NAME_NOT_SENT", "有姓名寫法無法送出查詢", "受檢對象沒有可查詢的姓名寫法，或有寫法含遮蔽字元、超過 200 字或在 50 個寫法之後而未送出；這些寫法不得視為查無裁判書。", "JudgmentQuery", Lookup),
        ("INPUT_PROBLEM", "MISSING", "缺檔", "必要檔案不存在。", "TxtCaseReader.RequiredFileProblem", Api + "#errors"),
        ("INPUT_PROBLEM", "DUPLICATE", "重複", "同一份必要檔案出現兩次，或兩個檔案讀成同一名稱。", "TxtCaseReader", Api + "#errors"),
        ("INPUT_PROBLEM", "MISSING_SECTION", "缺少區段", "案件資訊沒有「疑似符合的名單資料」區段。", "CaseTable.Read", Api + "#errors"),
        ("INPUT_PROBLEM", "MISSING_COLUMN", "缺少欄位", "疑似符合的名單資料缺少必要欄位。", "CaseTable.Read", Api + "#errors"),
        ("INPUT_PROBLEM", "PROFILE_ID_MISMATCH", "名單編號不符", "名單資料_<id> 檔內宣告的 Profile_ID 不是檔名的 id。", "TxtCaseReader.ReadFiles", Api + "#errors"),
        ("INPUT_PROBLEM", "NOT_IN_CASE_TABLE", "不在疑似名單表", "要求名單搜尋（searchList）時，請求送來的名單或新聞檔屬於疑似名單表以外的名單。", "TxtCaseReader.RequireFilesOfTableRows", Identity + "#the-list-search-of-a-case"),
    ];

    private static readonly CodeTable[] Owners = [SharedCodes.Table, new(Kinds, Rows), RetrievalCodes.Table, WebSearchCodes.Table, ReadingCodes.Table, IdentityCodes.Table];

    public static readonly CodeTable Table = new(Owners.SelectMany(t => t.EnumKinds).ToDictionary(), Owners.SelectMany(t => t.All.Values));
}
