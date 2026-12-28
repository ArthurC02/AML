using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Explanation;

internal static class SummarySentences
{
    public const string ListSeparator = "、";
    public const string PartSeparator = "；";

    public const string ProfileNotes = "Watchlist ProfileNotes";

    public static string Join(IEnumerable<string> values) => string.Join(ListSeparator, values);

    public static string JoinParts(IEnumerable<string> parts) => string.Join(PartSeparator, parts);

    public static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    public static string OrMissing(string? text, string missing = NotProvided) => string.IsNullOrEmpty(text) ? missing : text;

    public static string? GenderName(Gender? gender) => gender is { } known ? CodeCatalog.Name(known) : null;

    public static string Sentence(string text) => text + "。";

    public static string InBrackets(string? text) => $"（{text}）";

    public static string Noted(string? text, string? note) => text + InBrackets(note);

    public static string NewsSource(string? publisher, string? title) => $"{publisher}：{title}";

    public const string NotProvided = "未提供";
    public const string Provided = "已提供";
    public const string None = "無";
    public const string Customer = "客戶";

    public static string RelatedParty(string? relationship) => $"關聯人（{relationship}）";

    public static string DeathBeforeAccountOpening(PartialDate? death, PartialDate? opened) =>
        $"名單記載死亡日期 {death}，早於客戶開戶日期 {opened}；已故者不能開戶，可能是另一人，未自動判定，請覆核";

    public static string PersonalData(string datesOfBirth, string nationalities, string gender) => $"出生日期 {datesOfBirth}；國籍 {nationalities}；性別 {gender}；";

    public static string InternalData(string subject, string personalData, string document) => $"受檢對象為{subject}；{personalData}證件 {document}。";

    public static string Judged(string conditions) => $"判定為 {conditions}；";

    private static string Received(ProfileKey key) => key.IsJudgment ? "法院裁判書" : "收到網頁";

    private static string Document(ProfileKey key) => key.IsJudgment ? "裁判書" : "網頁";

    public static string DocumentFirm(ProfileKey key, string cites) => $"{Received(key)}的公司 {key}{cites}";

    public static string AssessedParty(ProfileKey key, string category, string tier) => $"由{Document(key)}判斷的模型列為負面事件的當事人（{Document(key)}類別 {category}，層級 {tier}），";

    public static string DocumentFirmLimits(ProfileKey key) => $"{Document(key)}沒有此公司的識別碼或其他欄位，只比對名稱；模型列出的當事人只是候選，不是此事件屬於此公司的證據。";

    public static string DocumentPerson(ProfileKey key, string cites) => $"{Received(key)}的人物 {key}{cites}";

    public static string DocumentPersonLimits(ProfileKey key, PartialDate? updatedOn, ModelStanding? readByModel) =>
        $"{Document(key)}除姓名旁所載者外沒有出生日期、國籍或性別欄位"
        + (updatedOn is { } updated ? $"；{Document(key)}未載發布日期，只載更新日期 {updated}（UPDATE_DATE），不作報導日期，所載年齡不比對" : "")
        + (readByModel is { } standing ? PartSeparator + ReadByModel(standing, InBrackets(Findings.ModelRead)) : "") + "。";

    public static string ReadByModel(ModelStanding standing, string code = "") => $"此人由新聞模型讀出{code}" + standing switch
    {
        ModelStanding.NotCurrent => "，讀出此人的模型版本已停用或不同，請以原文為準",
        ModelStanding.Unknown => "，無法確認讀出此人的模型版本是否為目前版本",
        _ => "",
    };

    public static string ListProfile(ProfileKey key, string categories, string cites) => $"名單 {key}（{categories}）{cites}";

    public static string AttachedNews(string? cites) => $"附加新聞{(cites is { } news ? "有" + news : "無")}。";

    public const string NotesAge = "名單附註事件時的年齡";
    public const string NewsDateAge = "附加新聞日期時的年齡";
    public const string NotesBirthDate = "名單附註所載出生日期";
    public const string DeathAndAccountOpening = "名單死亡日期與開戶日期";

    public static string CommonName(string numbers) => $"姓名常見，不以姓名與出生日期直接認定：{numbers}（{ReasonCodes.CommonNameNoDirectMatch}）";

    public static string ComparedFields(string agreeing, string conflicting, string unknown) =>
        $"相符：{agreeing}；不一致：{conflicting}；無法比對：{unknown}。";

    public static string SourcesDisagree(string fields) => $"來源不一致：{fields}與名單記錄不同，附加新聞可能不是這位名單人物的。";

    public const string MatchByWeight = $"身分判斷：是同一人（MATCH），比對權重達門檻，有高強度佐證且沒有反面證據（{ReasonCodes.FsWeightMatch}）";

    public static string MatchByNameAndBirth(string? nameNote) =>
        $"身分判斷：是同一人（MATCH），名單與受檢對象的姓名、完整出生日期、性別及國籍相符，且姓名在該國不常見（{nameNote}）";

    public const string MatchByDocument = "身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符";

    public static string MatchByDocumentAndBirth(string? documentNote, string? nameDetail) =>
        $"身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符（{documentNote}），"
        + $"完整出生日期相同，姓名不完全相同（{nameDetail}）";

    public const string MatchByImoNumber = "身分判斷：是同一實體（MATCH），名單與受檢對象的船舶 IMO 號碼相同，號碼通過 IMO 檢查碼，雙方沒有其他 IMO 號碼";

    public const string MatchByRegistration =
        "身分判斷：是同一實體（MATCH），名單與受檢對象的登記號碼及登記國相同，號碼符合該國格式（台灣為統一編號檢查碼），雙方沒有同一登記處的其他號碼";

    public static string Decided(IdentityResult identity, bool entity, string basis)
    {
        var words = identity.Decision switch
        {
            IdentityDecision.ProbableMatch => "很可能是",
            IdentityDecision.NoMatch => "不是",
            _ => "無法確定是否",
        };
        return $"身分判斷：{words}{(entity ? "同一實體" : "同一人")}（{EnumCodes.Code(identity.Decision)}，{basis}）";
    }

    public static string DecisionBasis(IdentityResult identity)
    {
        if (identity.HardConflict is { } hardConflict) return $"第一階段硬衝突 {hardConflict}";
        if (identity.Basis() == IdentityBasis.NoMatchByWeight) return $"比對權重 {ReasonCodes.FsWeightNoMatch}";
        return identity.Stage3Row is { } row ? $"第三階段第 {row} 列" : identity.ReasonCodes[0];
    }

    public static string PairResult(string label, string code) => $"；對外結果：{label}（{code}）";

    public static string ReviewPriority(string worded) => $"，複核優先序{worded}";

    public static string Reasons(string reasons) => $"；理由：{reasons}。名單條件與身分判斷各自獨立。";

    public const string HumansDispose = "系統判定身分，由人員決定處置。";

    public static string WeightTerm(string group, string weight, MatchWeightTerm term) =>
        group + $"（{term.Level}，{weight}{(term.USource is { } source ? $"，u 取自 {source}" : "")}{(term.ParametersFrom is { } from ? $"，沿用 {from} 的參數" : "")}）";

    public static string TotalWeight(string total, string threshold, string version) =>
        $"總權重 {total}{threshold}（參數版本 {version}）；權重是各項權重的總和（每項為 log2(m/u)，表示相符的層級最低為 0），不是機率。";

    public static string NotAbove(string threshold) => $"，不高於門檻 {threshold}";

    public static string NotBelow(string threshold) => $"，不低於門檻 {threshold}";

    public static string NoMatchByWeight(string terms) => $"比對權重判定不是同一人（{ReasonCodes.FsWeightNoMatch}）：不利的證據為{terms}；";

    public static string MatchByWeightTerms(string terms) => $"比對權重判定是同一人（{ReasonCodes.FsWeightMatch}）：相符的證據為{terms}；";

    public static string HardConflict(string hardConflict, IdentityBasis basis) => $"硬衝突 {hardConflict}" + basis switch
    {
        IdentityBasis.HeldByPendingRule => "，規則尚待驗證，不自動排除。",
        IdentityBasis.HeldForSourceQuality => "，但來源品質有疑慮（SOURCE_QUALITY_DOWNGRADE），維持人工複核，不自動排除。",
        _ => "，足以排除。",
    };

    public static string NoSupport(ProfileKey key) =>
        key.IsDocumentFirm ? "來源文件只列公司名稱，沒有識別碼或其他欄位；除名稱外，沒有任何佐證。" : "除姓名、國籍、性別等前提條件外，沒有任何佐證。";

    public static string Support(string items) => "佐證：" + items + "。";

    public static string SupportItem(string group, Evidence support, string? detail) =>
        $"{group}（{EnumCodes.Code(support.Group)}，強度 {EnumCodes.Code(support.Strength)}{(detail is null ? "" : "，" + detail)}）";

    public const string NoBilateralDirectIdentifier = "雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。";

    public static string KeyDataMissing(string worded, string fields) => $"{worded}：受檢對象的{fields}未提供或無法使用，而名單有可比對的值；缺資料不表示是或不是同一人。";

    public static string Recommended(string name, string code, string reasons) => $"第 22 條建議：{name}（{code}；{reasons}），僅供參考。";

    public static string NoRecommendation(string reasons) => $"第 22 條無法給建議（{reasons}）。";

    public static string PendingVerifications(string verifications) => $"待查核（尚未執行）：{verifications}。";

    public static string LegalStage(string stage, string? basis) => "法律階段 " + stage + (basis is { } b ? $"（依據：{b}）" : "");

    public static string Readers(string readers) => "各讀取者：" + readers;

    public const string NoAnswer = "回答缺值";

    public static string ReaderAnswer(StageReaderResult read, string answer)
    {
        var found = read.QuoteInText == true ? "原文可查到" : "原文查無";
        return (read.Item is { } i ? $"第 {i} 則新聞 " : "") + $"{read.Reader} {answer}" + (read.Quote is { } quote ? $"（引文「{quote}」，{found}）" : "");
    }

    public static string ConditionStatus(string status, string? codes) => "條件狀態 " + status + (codes is { } c ? "，" + c : "");
}
