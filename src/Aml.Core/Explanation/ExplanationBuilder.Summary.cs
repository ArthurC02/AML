using System.Globalization;
using System.Text;
using Aml.Core.Assessment;
using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Identity;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Explanation;

public static partial class ExplanationBuilder
{
    private static string InternalData(ScreenedSubject s, string subject) =>
        $"受檢對象為{subject}；出生日期 {OrMissing(s.DateOfBirth?.ToString())}；國籍 {OrMissing(Join(s.Nationalities))}；性別 {OrMissing(Gender(s.Gender))}；證件 {(s.Document is null ? "未提供" : "已提供")}。";

    private static string ExternalData(HitResult h, List<string> categories, List<ExplanationSource> sources, IReadOnlyList<NewsItem> news, Pages.PageJudgment? judgment)
    {
        var p = h.Profile;
        var hasNews = news.Count > 0;
        if (ProfileKeys.IsPageFirm(p.ProfileKey))
            return $"收到網頁的公司 {p.ProfileKey}{Cite(sources)}由網頁判斷的模型列為負面事件的當事人（網頁類別 {OrMissing(judgment?.Category is { } c ? EnumCodes.Code(c) : null)}，"
                + $"層級 {OrMissing(judgment?.Tier is { } t ? EnumCodes.Code(t) : null)}），判定為 {Join(h.Conditions.Select(Condition))}；網頁沒有此公司的識別碼或其他欄位，只比對名稱；"
                + "模型列出的當事人只是候選，不是此事件屬於此公司的證據。";
        if (ProfileKeys.IsWeb(p.ProfileKey))
            return $"收到網頁的人物 {p.ProfileKey}{Cite(sources)}判定為 {Join(h.Conditions.Select(Condition))}；網頁除姓名旁所載者外沒有出生日期、國籍或性別欄位"
                + ((hasNews ? news[0].UpdatedOn : null) is { } updated ? $"；網頁未載發布日期，只載更新日期 {updated}（UPDATE_DATE），不作報導日期，所載年齡不比對" : "")
                + (p.Findings.Contains(Findings.ModelRead) ? $"；此人由新聞模型讀出（{Findings.ModelRead}）" : "") + "。";
        return $"名單 {p.ProfileKey}（{Join(categories)}）{Cite(sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))}判定為 {Join(h.Conditions.Select(Condition))}；"
            + $"出生日期 {OrMissing(Join(p.DatesOfBirth.Select(d => d.ToString())))}；國籍 {OrMissing(Join(p.Citizenship))}；性別 {OrMissing(Gender(p.Gender))}；"
            + $"附加新聞{(hasNews ? "有" + Cite(sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : "無")}。";
    }

    // What attached news states next to the name has no row of its own: a conflict there is named in the summary.
    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [.. new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate, EvidenceGroup.StatedGender }.Select(g => (g, GroupWords(g)))];

    private static string AgreementsAndDifferences(List<ComparisonRow> rows, List<string> unknown, IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool newsDisagrees, string? deathFirst,
        bool commonName = false)
    {
        // The signals said in full, each with its code, before the lists; the conflicts some of them also lead or join.
        var said = new List<string>();
        var conflicts = new List<string>();
        // The advisory implausible age at a dated document is said first, in full, and leads the conflicts: it is the one
        // thing the reviewer must read, since nothing concluded on it.
        if (e.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Detail: ReasonCodes.AgeImplausibleAtDocument, Note: { } hint })
        {
            said.Add(hint);
            conflicts.Add(hint.StartsWith(EvidenceBuilder.NotesHintPrefix, StringComparison.Ordinal) ? "名單附註事件時的年齡" : "附加新聞日期時的年齡");
        }
        conflicts.AddRange(rows.Where(r => r.Status == ComparisonStatus.Conflict).Select(r => r.Field));
        conflicts.AddRange(NewsStated.Where(n => e.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict).Select(n => n.Label));
        if (e.GetValueOrDefault(EvidenceGroup.Name) is { Note: { } native } name && NativeNames.In(name))
            said.Add($"{native}（{ReasonCodes.NativeNameConflict}）");
        if (IdentityDecisionPolicy.NotesBirthDiffers(e))
        {
            said.Add($"{e[EvidenceGroup.DateOfBirth].Note}（{ReasonCodes.NotesBirthDateConflict}）");
            // Noted on the DOB row, whose status stays PROFILE_MISSING.
            conflicts.Add("名單附註所載出生日期");
        }
        if (IdentityDecisionPolicy.CalendarYearPattern(e))
            said.Add($"{e[EvidenceGroup.DateOfBirth].Note}（{ReasonCodes.DobCalendarYearPattern}）");
        if (deathFirst is not null)
        {
            said.Add($"{deathFirst}（{ReasonCodes.DeathBeforeAccountOpening}）");
            conflicts.Add("名單死亡日期與開戶日期");
        }
        if (commonName && e.GetValueOrDefault(EvidenceGroup.Name)?.Note is { } numbers)
            said.Add($"姓名常見，不以姓名與出生日期直接認定：{numbers}（{DirectNameBirthMatch.CommonName}）");

        // The Profile's own field agrees with the customer and the news next to the name says otherwise: said in words,
        // since the rows above show no conflict. Only with the pair's reason code, so the two never part.
        var disagreeing = !newsDisagrees ? "" : Join(NewsStated
            .Where(n => e.GetValueOrDefault(n.Group) is { Status: ComparisonStatus.Uncertain, Detail: ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference })
            .Select(n => n.Label));
        return string.Concat(said.Select(x => x + "。"))
            + $"相符：{OrMissing(Join(rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), "無")}；"
            + $"衝突：{OrMissing(Join(conflicts), "無")}；"
            + $"無法比對：{OrMissing(Join(unknown), "無")}。"
            + (disagreeing.Length > 0 ? $"來源不一致：{disagreeing}與名單記錄不同，附加新聞可能不是這位名單人物的。" : "");
    }

    // Said in words first; every code stays, in brackets, so the sentence can still be traced to /api/codes.
    private static string Conclusion(HitResult h) =>
        (h.Identity.Decision == IdentityDecision.Match
            ? (h.Identity.ReasonCodes is [var first, ..] ? first : null) switch
            {
                ReasonCodes.FsWeightMatch => $"身分判斷：是同一人（MATCH），比對權重達門檻，有高強度佐證且沒有反面證據（{ReasonCodes.FsWeightMatch}）",
                DirectNameBirthMatch.Reason =>
                    $"身分判斷：是同一人（MATCH），名單與受檢對象的姓名、完整出生日期、性別及國籍相符，且姓名在該國不常見（{h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Note}）",
                DirectDocumentMatch.Reason => "身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符",
                DirectDocumentBirthMatch.Reason =>
                    $"身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符（{h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Document)?.Note}），"
                    + $"完整出生日期相同，姓名不完全相同（{h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Detail}）",
                ReasonCodes.DirectEntityIdentifierMatch =>
                    (h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Detail == EvidenceDetails.SameImoNumber
                        ? "身分判斷：是同一實體（MATCH），名單與受檢對象的船舶 IMO 號碼相同，號碼通過 IMO 檢查碼，雙方沒有其他 IMO 號碼"
                        : "身分判斷：是同一實體（MATCH），名單與受檢對象的登記號碼及登記國相同，號碼符合該國格式（台灣為統一編號檢查碼），雙方沒有同一登記處的其他號碼")
                    + (h.Identity.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Note is { } differ ? $"（{differ}）" : ""),
                var code => throw new InvalidOperationException($"No MATCH rule is named {code}."),
            }
            : $"身分判斷：{IdentityWords(h.Identity.Decision, entity: !h.Profile.IsPersonRecord)}（{EnumCodes.Code(h.Identity.Decision)}，"
                + (h.Identity.HardConflict is { } hc ? $"第一階段硬衝突 {hc}）"
                    : h.Identity.ReasonCodes is [ReasonCodes.FsWeightNoMatch, ..] ? $"比對權重 {ReasonCodes.FsWeightNoMatch}）"
                    : h.Identity.Stage3Row is { } row ? $"第三階段第 {row} 列）" : $"{h.Identity.ReasonCodes[0]}）"))
        + $"；對外結果：{ResultWords(h.PairResult)}（{EnumCodes.Code(h.PairResult)}）"
        + (h.ReviewPriority is { } pr ? $"，複核優先序{PriorityWords(pr)}（{EnumCodes.Code(pr)}）" : "")
        + $"；理由：{Join(h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Select(Named))}。名單條件與身分判斷各自獨立。"
        + (h.Identity.Decision == IdentityDecision.Match ? "系統判定身分，由人員決定處置。" : "")
        + Disposition(h.Disposition);

    /// <summary>A code with its catalog name in front: 在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION).</summary>
    private static string Named(string code) => CodeCatalog.Find(code) is { } entry ? $"{entry.Name}（{code}）" : code;

    // An entity record (the entity decision) is worded as an entity, a Person record as a person.
    private static string IdentityWords(IdentityDecision d, bool entity)
    {
        var same = entity ? "同一實體" : "同一人";
        return d switch
        {
            IdentityDecision.Match => $"是{same}",
            IdentityDecision.ProbableMatch => $"很可能是{same}",
            IdentityDecision.NoMatch => $"不是{same}",
            _ => $"無法確定是否{same}",
        };
    }

    private static string ResultWords(ScreeningAssessment r) => r switch
    {
        ScreeningAssessment.Hit => "命中",
        ScreeningAssessment.NoHit => "未命中",
        ScreeningAssessment.Review => "需人工複核",
        ScreeningAssessment.NotEvaluated => "未評估",
        _ => "不適用",
    };

    private static string GroupWords(EvidenceGroup g) => g switch
    {
        EvidenceGroup.Name => "姓名",
        EvidenceGroup.Gender => "性別",
        EvidenceGroup.Nationality => "國籍",
        EvidenceGroup.DateOfBirth => "出生日期",
        EvidenceGroup.Document => "證件",
        EvidenceGroup.OtherIdentifier => "其他識別碼",
        EvidenceGroup.Employment => "任職機構",
        EvidenceGroup.Relationship => "關係人",
        EvidenceGroup.CompanyAssociation => "關聯公司",
        EvidenceGroup.Address => "地址",
        EvidenceGroup.StatedAge => "報導年齡",
        EvidenceGroup.TemporalRole => "時序",
        EvidenceGroup.EntityIdentifier => "登記號碼",
        EvidenceGroup.StatedBirthDate => "新聞所載出生日期",
        EvidenceGroup.StatedGender => "新聞所載性別",
        _ => EnumCodes.Code(g),
    };

    private static string PriorityWords(ReviewPriority p) => p switch { ReviewPriority.High => "高", ReviewPriority.Normal => "一般", _ => "低" };

    private static string Cite(IEnumerable<ExplanationSource> sources) => string.Concat(sources.Select(x => $"[{x.Ref}]"));

    /// <summary>
    /// The weight's conclusion as a reader checks it: for NO_MATCH each informative negative group, for MATCH each agreeing
    /// group, with its level and weight (and where the name's u came from, or the level whose parameters it borrows), the
    /// total against the threshold, the parameter version.
    /// </summary>
    private static string? WeightConclusion(IdentityResult r, FellegiSunterParameters weights)
    {
        if (r.MatchWeight is not { } w || r.ReasonCodes.Count == 0) return null;
        static string Bits(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
        string Term(MatchWeightTerm t) => (EnumCodes.TryParseCode<EvidenceGroup>(t.Level.Split(':')[0], out var g) ? GroupWords(g) : t.Level)
            + $"（{t.Level}，{Bits(t.Weight)}{(t.USource is { } source ? $"，u 取自 {source}" : "")}{(t.ParametersFrom is { } from ? $"，沿用 {from} 的參數" : "")}）";
        var tail = $"（參數版本 {w.ParameterVersion}）；權重是各項 log2(m/u) 的總和，不是機率。";
        return r.ReasonCodes[0] switch
        {
            ReasonCodes.FsWeightNoMatch => $"比對權重判定不是同一人（{ReasonCodes.FsWeightNoMatch}）：不利的證據為{Join(w.Terms.Where(t => t.Weight <= weights.InformativeNegativeWeight).Select(Term))}；"
                + $"總權重 {Bits(w.Total)}" + (weights.NoMatchAtOrBelow is { } low ? $"，不高於門檻 {Bits(low)}" : "") + tail,
            ReasonCodes.FsWeightMatch => $"比對權重判定是同一人（{ReasonCodes.FsWeightMatch}）：相符的證據為{Join(w.Terms.Where(t => t.Weight > 0).Select(Term))}；"
                + $"總權重 {Bits(w.Total)}" + (weights.MatchAtOrAbove is { } high ? $"，不低於門檻 {Bits(high)}" : "") + tail,
            _ => null,
        };
    }

    private static string KeyEvidence(HitResult h, List<Evidence> support, FellegiSunterParameters weights)
    {
        var sb = new StringBuilder();
        sb.Append(WeightConclusion(h.Identity, weights));
        if (h.Identity.HardConflict is { } hc)
            sb.Append("硬衝突 " + hc + (!HardConflictGate.ValidatedReasonCodes.Contains(hc) ? "，規則尚待驗證，不自動排除。"
                : h.Identity.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? "，但來源品質有疑慮（SOURCE_QUALITY_DOWNGRADE），維持人工複核，不自動排除。"
                : "，足以排除。"));
        sb.Append(support.Count == 0
            ? ProfileKeys.IsPageFirm(h.Profile.ProfileKey) ? "網頁只列公司名稱，沒有識別碼或其他欄位；除名稱外，沒有任何佐證。" : "除姓名、國籍、性別等前提條件外，沒有任何佐證。"
            : "佐證：" + Join(support.Select(v => $"{GroupWords(v.Group)}（{EnumCodes.Code(v.Group)}，強度 {EnumCodes.Code(v.Strength)}{(v.Detail is null ? "" : "，" + Named(v.Detail))}）")) + "。");
        if (h.Identity.ReasonCodes.Contains(ReasonCodes.NoBilateralDirectIdentifier))
            sb.Append("雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。");
        return sb.ToString();
    }

    // Advisory only: the final selection happens outside the system (docs/decisions.md#identity-and-identification).
    private static string Disposition(DispositionRecommendation d) =>
        (d.Recommendation is { } r
            ? $"第 22 條建議：{(r == Recommendation.OnList ? "列為名單對象" : "不列為名單對象")}（{EnumCodes.Code(r)}；{Join(d.ReasonCodes.Select(Named))}），僅供參考。"
            : $"第 22 條無法給建議（{Join(d.ReasonCodes.Select(Named))}）。")
        + (d.PendingChecks.Count > 0 ? $"待查核（尚未執行）：{Join(d.PendingChecks.Select(Named))}。" : "");

    private static string Condition(SourceCondition c)
    {
        var parts = new List<string>();
        if (c.RiskCategories.Count > 0) parts.Add(Join(c.RiskCategories));
        var stageShown = c.LegalStage != LegalStage.Unknown || c.StageReaders is not null;
        if (stageShown)
            parts.Add("法律階段 " + EnumCodes.Code(c.LegalStage) + (c.LegalStageBasis is { } b ? $"（依據：{Named(b)}）" : ""));
        if (c.StageReaders is { } readers)
        {
            parts.Add("各讀取者：" + Join(readers.Select(r => (r.Item is { } item ? $"第 {item} 則新聞 " : "")
                + $"{r.Reader} {(r.Stage is { } s ? EnumCodes.Code(s) : r.Outcome is { } outcome ? Named(outcome) : "回答缺值")}"
                + (r.Quote is { } q ? $"（引文「{q}」，{(r.QuoteInText == true ? "原文可查到" : "原文查無")}）" : ""))));
        }
        // Every reason code, by its catalog name: nothing is left out. A code already named as the stage basis is not repeated.
        var codes = c.ReasonCodes.Where(code => !(stageShown && code == c.LegalStageBasis)).Select(Named).ToList();
        if (c.Status != ConditionStatus.Hit) parts.Add("條件狀態 " + EnumCodes.Code(c.Status) + (codes.Count > 0 ? "，" + Join(codes) : ""));
        else parts.AddRange(codes);
        return EnumCodes.Code(c.Type) + (parts.Count > 0 ? $"（{string.Join("；", parts)}）" : "");
    }
}
