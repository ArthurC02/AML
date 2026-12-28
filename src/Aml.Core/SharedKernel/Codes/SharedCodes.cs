using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.SharedKernel.Codes;

public static class SharedCodes
{
    private const string Sources = "docs/feature/external-sources.md";
    private const string Identity = "docs/feature/identity-adjudication.md";
    private const string Extraction = "docs/feature/extraction-and-normalization.md";
    private const string Api = "docs/feature/pipeline-api-and-batch.md";
    private const string Platform = "docs/feature/platform-contract.md";
    private const string StrengthDoc = "docs/domain/identity-rules.md#support-strength";
    private const string GroupDoc = "docs/domain/identity-rules.md#evidence";
    private const string DatesDoc = "docs/domain/identity-rules.md#dates";

    private static readonly Dictionary<Type, string> Kinds = new()
    {
        [typeof(ComparisonStatus)] = "COMPARISON_STATUS",
        [typeof(Direction)] = "EVIDENCE_DIRECTION",
        [typeof(Strength)] = "EVIDENCE_STRENGTH",
        [typeof(OrganisationNameLevel)] = "DOCUMENT_FIRM_NAME_STATUS",
        [typeof(DocumentSource)] = "DOCUMENT_SOURCE",
        [typeof(EvidenceGroup)] = "EVIDENCE_GROUP",
        [typeof(Sensitivity)] = "SENSITIVITY",
        [typeof(DatePrecision)] = "DATE_PRECISION",
        [typeof(Gender)] = "PERSON_GENDER",
    };

    public static readonly CodeTable Table = new(Kinds,
    [
        ("EVIDENCE_DETAIL", "NOT_COMPARABLE", "無法比對", "雙方都有值但無法比對（不同證件類型或發證國；只有職業類別）；不阻擋第 4 列。", "EvidenceBuilder", Identity + "#reason-code-registry"),
        ("EVIDENCE_DETAIL", "NOT_A_DOCUMENT", "非身分證件", "參考號碼不是身分證件，不作證件比對。", "PairComparison.Rows", Identity + "#evidence-groups"),
        ("EVIDENCE_DETAIL", "SAME_IDENTIFIER_NATURE_UNCONFIRMED", "相同號碼，性質未確認", "雙方有相同的非證件識別碼，或自然人雙方有相同號碼但證件類型不是核發給單一自然人者（身分證、護照、居留證以外，例如戶口名簿）；性質未確認，僅 LOW 佐證，不會直接認定。", "EvidenceBuilder.OtherIdentifierEvidence / EvidenceBuilder.DocumentEvidence", Identity + "#evidence-groups"),
        ("EVIDENCE_DETAIL", "DIFFERENT_ORGANIZATION", "不同機構", "雙方任職機構不同；不是不一致（CONFLICT）。", "EvidenceBuilder.EmploymentEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "SAME_ORGANIZATION_SAME_PERIOD", "同機構同期間", "雙方在重疊期間任職同一機構；MEDIUM 佐證。", "EvidenceBuilder.EmploymentEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "SAME_ORGANIZATION_POSSIBLE_PERIOD", "同機構期間可能重疊", "雙方任職同一機構，所載期間可能重疊但無法確定（日期只到年或月，或缺結束日期）；不計分，供審查人員參考。", "EvidenceBuilder.EmploymentEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "SAME_ORGANIZATION_NO_COMMON_PERIOD", "同機構，無共同期間", "同一機構，但缺起始日期或期間確定不重疊；無法判定（UNCERTAIN）。", "EvidenceBuilder.EmploymentEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "SAME_NAMED_RELATIVE", "同名關係人", "雙方記載同名且同關係的關係人（冒號後為關係）；佐證。", "EvidenceBuilder.RelativeEvidence", Identity + "#evidence-groups"),
        ("EVIDENCE_DETAIL", "SAME_NAMED_SENIOR_MANAGER", "同名高階管理人", "法人件：雙方記載同名的高階管理人（職稱用語不必相同）；佐證。", "EvidenceBuilder.SeniorManagerEvidence", Identity + "#evidence-groups"),
        ("EVIDENCE_DETAIL", "SAME_IMO_NUMBER", "船舶 IMO 號碼相同", "非自然人記錄：DIRECT_ENTITY_IDENTIFIER_MATCH 由雙方相同、通過檢查碼的船舶 IMO 號碼判定（不是登記號碼）；UNIQUE 佐證。", "EntityDecision.Decide", Identity + "#direct-entity-identifier-match"),
        ("EVIDENCE_DETAIL", "SOFT_DIFFERENCE", "地址軟差異", "地址差異只是弱訊號，從不構成不一致（CONFLICT）；括號內為 Jaccard 相似度。", "EvidenceBuilder.AddressEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "SAME_ADDRESS_NO_PERIOD", "相同地址，無期間", "地址結構鍵相同，但雙方都沒有居住期間；不是佐證。", "EvidenceBuilder.AddressEvidence", Identity + "#comparison-rules"),
        ("EVIDENCE_DETAIL", "NOT_IDENTICAL_AFTER_NORMALIZATION", "正規化後仍不同", "姓名正規化後不完全相同；括號內為相似度。", "NameComparison.CompareNames", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", "NAME_ORDER_VARIANT", "姓名順序不同", "姓氏位置移動後姓名相同。", "NameComparison.CompareNames", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", "DIACRITIC_VARIANT", "變音符號差異", "去除變音符號後姓名相同。", "NameComparison.CompareNames", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", EvidenceDetails.RedactedName, "姓名已遮蔽", "收到網頁或裁判書中此人的姓名寫法都含遮蔽字元（王○明）；不比對，不是候選人。", "DocumentCandidates.Screen", Sources + "#redacted-names"),
        ("EVIDENCE_DETAIL", EvidenceDetails.OrgNameFull, "公司名稱全名相同", "法人與名單組織記錄或收到網頁、裁判書所列的公司：名稱的比對鍵相同（與姓名 EXACT 同一個鍵）；姓名證據為 EXACT。", "OrganisationNames.Compare", Identity + "#organisation-name-comparison"),
        ("EVIDENCE_DETAIL", EvidenceDetails.OrgNameStem, "公司名稱主體相同", "法人與名單組織記錄或收到網頁、裁判書所列的公司：全名不同，去除分支機構與一個公司類型後的名稱主體相同，且至少 4 字；姓名證據為 PARTIAL。", "OrganisationNames.Compare", Identity + "#organisation-name-comparison"),
        ("EVIDENCE_DETAIL", EvidenceDetails.OrgNameStemShort, "公司名稱主體相同（短）", "法人與名單組織記錄或收到網頁、裁判書所列的公司：全名不同，名稱主體相同但只有 2 或 3 字；短的名稱主體常與其他商號相同（量測：2 字時 32.6%），姓名證據為 PARTIAL，複核優先序 LOW；名單搜尋不以短的名稱主體找組織。", "OrganisationNames.Compare", Identity + "#organisation-name-comparison"),
        ("EVIDENCE_DETAIL", EvidenceDetails.NotComparableCrossScript, "跨文字無法比對", "雙方姓名沒有共同的文字系統：自然人姓名為 PARTIAL；法人與組織記錄或網頁所列公司的名稱（一方只有中文寫法、另一方只有其他寫法，常見的譯名）為無法判定（UNCERTAIN），不算相符也不算不一致，名稱差異提示不列出。", "NameComparison.CompareNames, OrganisationNames.Compare", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", "VARIANT_CHARACTERS", "異體字", "受控異體字轉換後姓名相同。", "NameComparison.CompareNames", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", "ROMANIZATION_VARIANT", "拼音系統差異", "羅馬拼音在不同拼音系統下讀音相同。", "NameComparison.CompareNames", Identity + "#name-comparison"),
        ("EVIDENCE_DETAIL", "PROFILE_MULTIPLE_DOB", "名單多個出生日期", "相符的出生日期只是名單眾多或分散的值之一；不是佐證。", "EvidenceBuilder.Build", Identity + "#reason-code-registry"),

        ("DATA_QUALITY", "HISTORICAL_ADMIN_DIVISION", "舊行政區劃", "地址使用已改制的行政區名稱。", "TxtCaseReader", Extraction + "#taiwan-address-normalization"),
        ("DATA_QUALITY", "POSTAL_CODE_ONLY", "僅有郵遞區號", "地址欄只有郵遞區號。", "TxtCaseReader", Extraction + "#taiwan-address-normalization"),
        ("DATA_QUALITY", "DUPLICATED_ADDRESS_LINE", "地址重複", "同一地址行重複出現。", "TxtCaseReader", Extraction + "#quality-findings"),
        ("DATA_QUALITY", "UNSUPPORTED_ATTACHMENT", "不支援的附件", "附件格式不支援，未讀取。", "CaseExport", Extraction + "#quality-findings"),
        ("DATA_QUALITY", "LEGACY_RECORD_BOUNDARY_UNCLEAR", "舊處理紀錄邊界不清", "舊系統處理紀錄的分段無法確定。", "TxtCaseReader", Extraction + "#legacy-review-records"),
        ("DATA_QUALITY", "UNPARSEABLE", "無法解析", "表格列或標題無法讀取（冒號後為位置）；UNPARSEABLE:ProfileNotes 為名單附註未讀（超過 32,767 字），附註內容不明，擋下自動 MATCH。", "TxtCaseReader / ProfileExportReader / IdentityDecisionPolicy", Extraction + "#quality-findings"),
        ("DATA_QUALITY", "FIELD_CONFLICT", "欄位矛盾", "國家欄位與地址內容矛盾，或名單的死亡日期早於其出生日期。", "TxtCaseReader / IdentityDecisionPolicy", Extraction + "#quality-findings"),
        ("DATA_QUALITY", "AMBIGUOUS", "值不明確", "國家值無法唯一對應到國家、名單的已故?旗標無法讀取、名單的死亡日期有不同的值，或關聯人檔案中無法確定哪一段是受檢對象（AMBIGUOUS:參考號碼，不讀任何欄位），不參與比對（冒號後為欄位）。", "TxtCaseReader / ProfileExportReader", Extraction + "#country-roles"),
        ("DATA_QUALITY", "RELATED_PARTY_NOT_FOUND", "關聯人記錄不在檔案中", "關聯人檔案中沒有參考號碼與案件資訊的關聯方參考號碼相同的記錄（含檔案或案件資訊未載參考號碼），不讀任何欄位，以免把他人的資料當成受檢對象。", "TxtCaseReader", Extraction + "#file-layouts"),
        ("DATA_QUALITY", "DATE_AFTER_ANALYSIS_DATE", "日期晚於分析日", "日期晚於分析日，不是真實日期，視為缺漏、不參與比對（冒號後為欄位）。", "IdentityDecisionPolicy.Decide", Extraction + "#date-precision"),
        ("DATA_QUALITY", "FIELD_TRUNCATED", "欄位超過長度上限", "文字欄位超過長度上限（名單附註 32,767 字，即工作表一格的上限），只保留前段（冒號後為欄位）；完整原文仍在案件輸入檔中。名單附註被截斷時，未讀的後段可能記載出生日期，擋下自動 MATCH。", "ProfileNotesReader", Extraction + "#profile-notes"),
        ("DATA_QUALITY", "ENCODING_FALLBACK", "編碼改用 CP950", "檔案不是 UTF-8，改以 CP950（Big5）讀取（冒號後為檔名）。", "TextFiles.Decode / CaseExport", Extraction + "#encoding"),
        ("DATA_QUALITY", "FIELD_ABSENT", "欄位不存在", "身分比對用的欄位不在檔案中（冒號後為欄位）。", "ExportCells", Extraction + "#missing-values"),
        ("DATA_QUALITY", "FIELD_BLANK", "欄位空白", "身分比對用的欄位空白（冒號後為欄位）。", "ExportCells", Extraction + "#missing-values"),
        ("DATA_QUALITY", "PLACEHOLDER_DASH", "欄位為破折號", "身分比對用的欄位只有破折號（冒號後為欄位）。", "ExportCells", Extraction + "#missing-values"),
        ("DATA_QUALITY", "PLACEHOLDER_TEXT", "欄位為佔位文字", "身分比對用的欄位只有「無」等佔位文字（冒號後為欄位）。", "ExportCells", Extraction + "#missing-values"),
        ("DATA_QUALITY", "MALFORMED", "格式錯誤", "值的格式不正確，視為不明確。", "TxtCaseReader", Extraction + "#quality-findings"),

        ("COMPARISON_STATUS", "EXACT", "一致", "雙方值相同。", "EvidenceBuilder", Identity + "#comparison-rules"),
        ("COMPARISON_STATUS", "PARTIAL", "部分一致", "在較粗的精度上相符，或部分相同。", "EvidenceBuilder", Identity + "#comparison-rules"),
        ("COMPARISON_STATUS", "CONFLICT", "不一致", "雙方值互相矛盾。", "EvidenceBuilder", Identity + "#comparison-rules"),
        ("COMPARISON_STATUS", "UNCERTAIN", "無法判定", "雙方都有值，但無法判斷是否相同。", "EvidenceBuilder", Identity + "#comparison-rules"),
        ("COMPARISON_STATUS", "SUBJECT_MISSING", "無資料", "受檢對象沒有此項資料。與 PROFILE_MISSING 同一用語，以代碼區分。", "EvidenceBuilder", Identity + "#comparison-rules"),
        ("COMPARISON_STATUS", "PROFILE_MISSING", "無資料", "名單沒有此項資料。與 SUBJECT_MISSING 同一用語，以代碼區分。", "EvidenceBuilder", Identity + "#comparison-rules"),

        ("EVIDENCE_DIRECTION", "PREREQUISITE", "前提", "證據方向：姓名、國籍與性別的證據，比對並列出，從不算作支持。", "EvidenceBuilder", Api + "#evidence"),
        ("EVIDENCE_DIRECTION", "SUPPORT", "支持", "證據方向：此項證據支持是同一人。", "EvidenceBuilder", Api + "#evidence"),
        ("EVIDENCE_DIRECTION", "NEUTRAL", "中性", "證據方向：此項證據既不支持也不反對是同一人，例如無法判定或無資料的比對。", "EvidenceBuilder", Api + "#evidence"),
        ("EVIDENCE_DIRECTION", "CONFLICT", "不一致", "證據方向：此項證據指向不是同一人。", "EvidenceBuilder", Api + "#evidence"),
        ("EVIDENCE_STRENGTH", "NONE", "無", "支持強度：此項證據不是佐證。", "EvidenceBuilder", StrengthDoc),
        ("EVIDENCE_STRENGTH", "LOW", "低", "支持強度：偶然相符的機會最高的佐證，例如出生日期只相符到年。", "EvidenceBuilder", StrengthDoc),
        ("EVIDENCE_STRENGTH", "MEDIUM", "中", "支持強度：偶然相符的機會較低的佐證，例如出生日期相符到月。", "EvidenceBuilder", StrengthDoc),
        ("EVIDENCE_STRENGTH", "HIGH", "高", "支持強度：偶然相符的機會很低的佐證，例如雙方完整出生日期相符。", "EvidenceBuilder", StrengthDoc),
        ("EVIDENCE_STRENGTH", "UNIQUE", "唯一", "支持強度：幾乎不會偶然相符的佐證：核發給單一自然人的同一證件號碼。", "EvidenceBuilder", StrengthDoc),
        ("EVIDENCE_GROUP", "NAME", "姓名", "證據群組：姓名；別名、曾用名與各種拼音寫法都在此群組內比對。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "GENDER", "性別", "證據群組：名單本身的性別欄位與受檢對象的性別。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "NATIONALITY", "國籍", "證據群組：國籍或所在地國家。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "DATE_OF_BIRTH", "出生日期", "證據群組：名單本身的出生日期，依雙方可得的精度比對。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "IDENTITY_DOCUMENT", "證件", "證據群組：身分證、護照、居留證等身分證件的號碼。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "OTHER_IDENTIFIER", "其他識別碼", "證據群組：不是身分證件的參考號碼或其他標示的識別碼，保留來源標示，不當作證件。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "EMPLOYMENT", "任職機構", "證據群組：職業或任職機構與其期間。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "RELATIONSHIP", "關係人", "證據群組：雙方記載的親屬或其他關係人。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "COMPANY_ASSOCIATION", "關聯公司", "證據群組：雙方記載的關聯公司。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "ADDRESS", "地址", "證據群組：地址。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "STATED_AGE", "報導年齡", "證據群組：附加新聞、收到網頁或裁判書在此人姓名旁所載的年齡。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "TEMPORAL_ROLE", "時序", "證據群組：受檢對象在名單記載的事件或職務起始時的年齡是否合理。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "ENTITY_IDENTIFIER", "登記號碼", "證據群組：法人的登記號碼或船舶的 IMO 號碼。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "STATED_BIRTH_DATE", "新聞所載出生日期", "證據群組：附加新聞、收到網頁或裁判書在此人姓名旁所載的出生日期。", "EvidenceBuilder", GroupDoc),
        ("EVIDENCE_GROUP", "STATED_GENDER", "新聞所載性別", "證據群組：附加新聞、收到網頁或裁判書在此人姓名旁所載的性別。", "EvidenceBuilder", GroupDoc),
        ("SENSITIVITY", "PERSONAL", "個人資料", "x-sensitivity：姓名、出生與死亡日期、地址，以及引用它們的文字。", "CaseSchemas", Api + "#published-schemas"),
        ("SENSITIVITY", "IDENTIFIER", "識別碼", "x-sensitivity：證件與識別碼號碼，不論是否遮罩；可能存放這類號碼的欄位亦同。", "CaseSchemas", Api + "#published-schemas"),
        ("DATE_PRECISION", "YEAR", "年", "日期只寫到年；不改寫成完整日期。", "PartialDate.Parse", DatesDoc),
        ("DATE_PRECISION", "MONTH", "年月", "日期寫到年與月。", "PartialDate.Parse", DatesDoc),
        ("DATE_PRECISION", "DAY", "年月日", "完整日期，寫到年、月、日。", "PartialDate.Parse", DatesDoc),
        ("PERSON_GENDER", "MALE", "男", "受檢對象、名單記錄或其關係人的性別欄位：男性。", "SourceValues", GroupDoc),
        ("PERSON_GENDER", "FEMALE", "女", "受檢對象、名單記錄或其關係人的性別欄位：女性。", "SourceValues", GroupDoc),

        ("PROBLEM", ProblemCodes.InvalidRequest, "請求無效", "參數或內容不符合端點要求；依 fix 修正後重送。", "Api", Api + "#errors"),
        ("PROBLEM", ProblemCodes.NotFound, "找不到", "案件、revision、名單、網頁或路徑不存在。", "Api", Api + "#errors"),
        ("PROBLEM", ProblemCodes.HttpError, "HTTP 錯誤", "其他 4xx，例如方法不允許；依 status 處理。", "Api", Api + "#errors"),
        ("PROBLEM", ProblemCodes.InternalError, "系統錯誤", "未預期的錯誤；不需修改請求，稍後重試或通報。", "Api", Api + "#errors"),
        ("PROBLEM", ProblemCodes.CallerNotAllowed, "呼叫端沒有權限", "公開資料平台（Platform:Role 為 evidence-api）：權杖所屬的服務帳號不在 Callers 設定內，或該呼叫端沒有此操作或索取網頁內文（includeText）的權限（403）；請求未處理。由平台維運人員設定後才會改變；銀行主機視為平台無法使用（PLATFORM_UNAVAILABLE）。", "CallerChecks", Platform + "#callers"),
        ("PROBLEM", PlatformUnavailableException.Code, "公開資料平台無法使用", "設定 Platform:Url 時，讀取附加新聞法律階段與摘要（digest）並保存收到網頁的公開資料平台連不上、逾時（Platform:TimeoutSeconds）、回應 5xx、408、429，或回應 200 卻不是 JSON、或本主機讀不懂（缺必要欄位、代碼不識或內容自相矛盾）（503）；本主機取不到身分權杖（identity token，未送出請求）、平台拒絕本主機的身分（401、403，剛授予的權限需數分鐘生效），以及平台上新聞模型失敗（平台回應 500）亦以此碼到達。銀行主機的 API 不以此回應：案件照常分析並寫入 revision，未取得的網頁列為仍在讀取，未判讀的新聞帶 STAGE_NEWS_NOT_READ，由 PIN_CASE_DOCUMENTS 工作補讀。平台對外的服務（Platform:Role 為 evidence-api）得不到內部 search 服務的回應時，平台自身亦以此碼回應（503）。工作以此為 errorCode：PIN_CASE_DOCUMENTS 延後，不計入嘗試，最多等待 CaseDocuments:MaxWaitMinutes；SEARCH_WEB 與 LOOK_UP_JUDGMENTS 延後，不計入嘗試，最多等待 CaseWorkflow:MaxWaitHours，時限到時記下未查的原因，案件繼續。Platform:TimeoutSeconds 不短於工作剩餘時間時，平台無回應的嘗試由工作自身期限先結束，記為 TIMEOUT。", "PlatformNewsStageReadings", Api + "#errors"),
        ("DOCUMENT_SOURCE", "WEB_PAGE", "網頁", "文件為收到網址的網頁；文件代碼為 WEB: 加網頁編號。", "DocumentKeys", Platform + "#operations"),
        ("DOCUMENT_SOURCE", "JUDGMENT", "裁判書", "文件為依排程收集的法院裁判書；文件代碼為 JY: 加法院的裁判書識別碼。", "DocumentKeys", Platform + "#operations"),
        ("DOCUMENT_FIRM_NAME_STATUS", "FULL", "全名相同", "受檢對象名稱與文件所列公司名稱（照原文）的比對鍵相同；名稱相符。同一文件名稱相符的公司合為一個候選人（相符最好者），其餘列以 sameAs 指向它。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "STEM", "名稱主體相同", "全名不同，去除結尾的英文公司類型字、分支機構與一個中文公司類型後相同，且至少 4 字（stemLength 為字數）；名稱相符。同一文件名稱相符的公司合為一個候選人，其餘列以 sameAs 指向它。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "SHORT_STEM", "名稱主體相同（短）", "全名不同，名稱主體相同但只有 2 或 3 字（stemLength 為字數）；名稱相符，複核優先序 LOW。同一文件名稱相符的公司合為一個候選人，其餘列以 sameAs 指向它。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "DIFFERENT", "名稱不同", "全名與名稱主體都不同（或名稱主體不足 2 字）；不是候選人，仍列出。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "CROSS_SCRIPT", "跨文字無法比對", "受檢對象名稱與文件所列公司名稱沒有共同的文字系統（一方只有中文寫法，另一方只有其他寫法）；未比對，不算相符，不是候選人，仍列出。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "SUBJECT_UNNAMED", "受檢對象無可比對名稱", "受檢對象沒有可比對的名稱（空白或遮蔽）；不是候選人，仍列出。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
        ("DOCUMENT_FIRM_NAME_STATUS", "PROFILE_UNNAMED", "公司名稱無法比對", "文件所列的公司名稱沒有可比對的寫法（空白或遮蔽）；不是候選人，仍列出。", "DocumentCandidates.Screen", Identity + "#organisation-name-comparison"),
    ]);
}
