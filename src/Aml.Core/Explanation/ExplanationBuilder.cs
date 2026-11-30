using System.Text;
using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Ports;
using Aml.Core.Retrieval;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Explanation;

/// <summary>Builds the reviewer and audit view (pipeline-api-and-batch.md, explanation contents).</summary>
public static partial class ExplanationBuilder
{
    private const int MaskKeptPrefix = 3;
    private const int MaskKeptSuffix = 2;

    /// <param name="asOf">The analysis date: with it the age row also says the age on that day; without it only the birth date.</param>
    public static CaseExplanation Build(CaseInput input, CaseAnalysis analysis, IReadOnlyList<PairChange>? changes = null, INewsModel? newsModel = null, DateOnly? asOf = null)
    {
        var rowsByProfile = input.Rows.ToLookup(r => ProfileKeys.KeyOf(r.ProfileId));
        return new(CaseLifecycle.Aggregate(analysis),
            analysis.Hits.Select((h, i) => Hit(i + 1, input, h, rowsByProfile[h.Profile.ProfileKey].ToList(), newsModel, asOf)).ToList(),
            analysis.NotEvaluatedProfiles,
            input.ImportedDecisions,
            changes);
    }

    private static HitExplanation Hit(int number, CaseInput input, HitResult h, List<CandidateRow> candidateRows, INewsModel? newsModel, DateOnly? asOf)
    {
        var s = input.Subject;
        var p = h.Profile;
        var e = h.Identity.Evidence;
        var rows = Comparison(s, p, e, asOf);
        var subject = ScreenedSubjectLabel(s);
        var categories = p.Categories.Select(c => c.Subcategory is null ? c.Category : $"{c.Category} / {c.Subcategory}").ToList();
        var support = e.Values.Where(v => v.IsSupport).ToList();
        var unknown = rows.Where(r => IsUnknown(r.Status)).Select(r => r.Field).ToList();
        IReadOnlyList<NewsItem> news = Pages.PageCandidates.Find(input, p.ProfileKey) is var (page, person) ? [Pages.PageCandidates.News(page, person)]
            : input.NewsByProfileId.GetValueOrDefault(ProfileKeys.IdOf(p.ProfileKey)) ?? [];
        var sources = Sources(p, news, h.Conditions);
        // One digest per news item, each citing its own source; the news sources follow the Profile's own, in item order.
        var newsRefs = sources.Where(x => x.UsedFor != SourceUse.ProfileRecord).Select(x => x.Ref).ToList();
        var digests = news.Select((n, i) => NewsDigests.Build(n, p.Names, newsRefs[i], newsModel)!).ToList();

        return new HitExplanation(
            HitNumber: number,
            ScreenedSubject: subject,
            ProfileId: ProfileKeys.IdOf(p.ProfileKey),
            ProfileKey: p.ProfileKey,
            ProfileName: p.Names.Count > 0 ? p.Names[0] : null,
            MatchedNames: candidateRows.Select(r => r.MatchedName).Distinct().ToList(),
            IsRca: candidateRows.Any(r => r.IsRca),
            SourceCategories: categories,
            SourceConditions: h.Conditions,
            AttachedNews: news.Count > 0,
            Comparison: rows,
            RelatedParties: RelatedParties(s, p),
            Support: support,
            Conflicts: e.Values.Where(v => v.Status == ComparisonStatus.Conflict).ToList(),
            UnknownFields: unknown,
            HardConflict: h.Identity.HardConflict,
            Stage3Row: h.Identity.Stage3Row,
            WouldChangeIf: IdentityDecisionPolicy.Contrast(h.Identity),
            IdentityDecision: h.Identity.Decision,
            PairResult: h.PairResult,
            ReviewPriority: h.ReviewPriority,
            PairReasonCodes: h.PairReasonCodes,
            Disposition: h.Disposition,
            ReasonCodes: h.Identity.ReasonCodes,
            DataQualityFindings: DataQualityFindings(s, p),
            Sources: sources,
            Summary: new ExplanationSummary(
                InternalData: InternalData(s, subject),
                ExternalData: ExternalData(h, categories, sources, news),
                AgreementsAndDifferences: AgreementsAndDifferences(rows, unknown, h.Identity.Evidence, h.PairReasonCodes.Contains(AssessmentPolicy.AttachedNewsDisagreesWithProfile),
                    h.Identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening) ? $"名單記載死亡日期 {p.DateOfDeath}，早於客戶開戶日期 {s.AccountOpenedOn}；已故者不能開戶，可能是另一人，未自動判定，請覆核" : null),
                KeyEvidenceOrGaps: KeyEvidence(h, support),
                Conclusion: Conclusion(h)),
            NewsDigest: digests.FirstOrDefault())
        {
            MoreNewsDigests = digests.Count > 1 ? digests[1..] : null,
        };
    }

    private static string ScreenedSubjectLabel(ScreenedSubject s)
    {
        var role = s.Role == SubjectRole.Customer ? "客戶" : $"關聯人（{s.Relationship}）";
        return $"{role} {string.Join(" / ", s.Names)}";
    }

    private static bool IsUnknown(ComparisonStatus status) =>
        status is ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing or ComparisonStatus.Uncertain;

    private static List<string> DataQualityFindings(ScreenedSubject s, SourceProfile p) =>
        s.Findings.Concat(s.Addresses.Select(a => a.Detail).OfType<string>()).Concat(p.Findings).Distinct().ToList();

    private static List<RelatedParty> RelatedParties(ScreenedSubject s, SourceProfile p) =>
        (s.Relatives ?? []).Select(r => new RelatedParty("SUBJECT", r.Name, r.Relation, r.IsEntity))
            .Concat(p.Relationships.Select(r => new RelatedParty("PROFILE", r.Name, r.Relation, r.IsEntity, r.ProfileId))).ToList();

    // The Profile's own sources, each news item in order (the first without a document ID is <key>#news, the n-th <key>#news-n),
    // then the Profile's notes, which are part of the record itself.
    private static List<ExplanationSource> Sources(SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<SourceCondition> conditions)
    {
        var sources = p.Sources.Select((x, i) => new ExplanationSource($"S{i + 1}", x.Id, x.Name, x.Url, x.PublishedOn, x.RetrievedOn, SourceUse.ProfileRecord, true)).ToList();
        foreach (var (n, i) in news.Select((n, i) => (n, i)))
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", n.DocumentId ?? (i == 0 ? $"{p.ProfileKey}#news" : $"{p.ProfileKey}#news-{i + 1}"),
                $"{n.Publisher}：{n.Title}", n.Url, n.PublishedOn?.ToString(), n.RetrievedOn,
                conditions.Any(c => c.Type == ListType.AdverseMedia) ? SourceUse.LegalStage : SourceUse.Context, true));
        if (p.Notes is not null)
            sources.Add(new ExplanationSource($"S{sources.Count + 1}", $"{p.ProfileKey}#notes", "Watchlist ProfileNotes", null, null, null, SourceUse.ProfileRecord, true));
        return sources;
    }

    private static string InternalData(ScreenedSubject s, string subject) =>
        $"受檢對象為{subject}；出生日期 {OrMissing(s.DateOfBirth?.ToString())}；國籍 {OrMissing(Join(s.Nationalities))}；性別 {OrMissing(Gender(s.Gender))}；證件 {(s.Document is null ? "未提供" : "已提供")}。";

    private static string ExternalData(HitResult h, List<string> categories, List<ExplanationSource> sources, IReadOnlyList<NewsItem> news)
    {
        var p = h.Profile;
        var hasNews = news.Count > 0;
        if (ProfileKeys.IsWeb(p.ProfileKey))
            return $"收到網頁的人物 {p.ProfileKey}{Cite(sources)}判定為 {Join(h.Conditions.Select(Condition))}；網頁除姓名旁所載者外沒有出生日期、國籍或性別欄位"
                + ((hasNews ? news[0].UpdatedOn : null) is { } updated ? $"；網頁未載發布日期，只載更新日期 {updated}（UPDATE_DATE），不作報導日期，所載年齡不比對" : "")
                + (p.Findings.Contains(Pages.PageCandidates.ModelRead) ? "；此人由新聞模型讀出（MODEL_READ）" : "") + "。";
        return $"名單 {p.ProfileKey}（{Join(categories)}）{Cite(sources.Where(x => x.UsedFor == SourceUse.ProfileRecord))}判定為 {Join(h.Conditions.Select(Condition))}；"
            + $"出生日期 {OrMissing(Join(p.DatesOfBirth.Select(d => d.ToString())))}；國籍 {OrMissing(Join(p.Citizenship))}；性別 {OrMissing(Gender(p.Gender))}；"
            + $"附加新聞{(hasNews ? "有" + Cite(sources.Where(x => x.UsedFor != SourceUse.ProfileRecord)) : "無")}。";
    }

    // What attached news states next to the name has no row of its own: a conflict there is named in the summary.
    private static readonly (EvidenceGroup Group, string Label)[] NewsStated =
        [(EvidenceGroup.StatedAge, "報導年齡"), (EvidenceGroup.StatedBirthDate, "新聞所載出生日期"), (EvidenceGroup.StatedGender, "新聞所載性別")];

    // The advisory implausible age at a dated document is said first, in full, and leads the conflicts: it is the one thing
    // the reviewer must read, since nothing concluded on it.
    private static string[] DocumentAgeHintLabel(string? hint) =>
        hint is null ? [] : [hint.StartsWith(EvidenceBuilder.NotesHintPrefix, StringComparison.Ordinal) ? "名單附註事件時的年齡" : "附加新聞日期時的年齡"];

    private static string? DocumentAgeHint(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.TemporalRole) is { Detail: ReasonCodes.AgeImplausibleAtDocument, Note: { } note } ? note : null;

    private static string AgreementsAndDifferences(List<ComparisonRow> rows, List<string> unknown, IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool newsDisagrees, string? deathFirst) =>
        (DocumentAgeHint(e) is { } hint ? $"{hint}。" : "")
        + (e.GetValueOrDefault(EvidenceGroup.Name) is { Note: { } native } name && NativeNames.In(name) ? $"{native}（{ReasonCodes.NativeNameConflict}）。" : "")
        + (IdentityDecisionPolicy.NotesBirthDiffers(e) ? $"{e[EvidenceGroup.DateOfBirth].Note}（{ReasonCodes.NotesBirthDateConflict}）。" : "")
        + (deathFirst is null ? "" : $"{deathFirst}（{ReasonCodes.DeathBeforeAccountOpening}）。")
        + $"相符：{OrMissing(Join(rows.Where(r => r.Status is ComparisonStatus.Exact or ComparisonStatus.Partial).Select(r => r.Field)), "無")}；"
        + $"衝突：{OrMissing(Join(DocumentAgeHintLabel(DocumentAgeHint(e)).Concat(rows.Where(r => r.Status == ComparisonStatus.Conflict).Select(r => r.Field))
            .Concat(NewsStated.Where(n => e.GetValueOrDefault(n.Group)?.Status == ComparisonStatus.Conflict).Select(n => n.Label))
            // The notes' birth date (NOTES_BIRTH_DATE_CONFLICT) is noted on the DOB row, whose status stays PROFILE_MISSING.
            .Concat(IdentityDecisionPolicy.NotesBirthDiffers(e) ? ["名單附註所載出生日期"] : [])
            .Concat(deathFirst is null ? [] : ["名單死亡日期與開戶日期"])), "無")}；"
        + $"無法比對：{OrMissing(Join(unknown), "無")}。"
        // The Profile's own field agrees with the customer and the news next to the name says otherwise: said in words,
        // since the rows above show no conflict. Only with the pair's reason code, so the two never part.
        + (!newsDisagrees ? "" : Join(NewsStated.Where(n => e.GetValueOrDefault(n.Group) is { Status: ComparisonStatus.Uncertain, Detail: ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference })
            .Select(n => n.Label)) is { Length: > 0 } disagreeing ? $"來源不一致：{disagreeing}與名單記錄不同，附加新聞可能不是這位名單人物的。" : "");

    // Said in words first; every code stays, in brackets, so the sentence can still be traced to /api/codes.
    private static string Conclusion(HitResult h) =>
        $"身分判斷：{IdentityWords(h.Identity.Decision)}（{CaseJson.Code(h.Identity.Decision)}，"
        + (h.Identity.HardConflict is { } hc ? $"第一階段硬衝突 {hc}）"
            : h.Identity.Stage3Row is { } row ? $"第三階段第 {row} 列）" : $"{h.Identity.ReasonCodes[0]}）")
        + $"；對外結果：{ResultWords(h.PairResult)}（{CaseJson.Code(h.PairResult)}）"
        + (h.ReviewPriority is { } pr ? $"，複核優先序{PriorityWords(pr)}（{CaseJson.Code(pr)}）" : "")
        + $"；理由：{Join(h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Select(Named))}。名單條件與身分判斷各自獨立。"
        + Disposition(h.Disposition);

    /// <summary>A code with its catalog name in front: 在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION).</summary>
    private static string Named(string code) => CodeCatalog.Find(code) is { } entry ? $"{entry.Name}（{code}）" : code;

    private static string IdentityWords(IdentityDecision d) => d switch
    {
        IdentityDecision.ProbableMatch => "很可能是同一人",
        IdentityDecision.NoMatch => "不是同一人",
        _ => "無法確定是否同一人",
    };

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
        _ => "新聞所載性別",
    };

    private static string PriorityWords(ReviewPriority p) => p switch { ReviewPriority.High => "高", ReviewPriority.Normal => "一般", _ => "低" };

    private static string Cite(IEnumerable<ExplanationSource> sources) => string.Concat(sources.Select(x => $"[{x.Ref}]"));

    private static string KeyEvidence(HitResult h, List<Evidence> support)
    {
        var sb = new StringBuilder();
        if (h.Identity.HardConflict is { } hc)
            sb.Append("硬衝突 " + hc + (!HardConflictGate.ValidatedReasonCodes.Contains(hc) ? "，規則尚待驗證，不自動排除。"
                : h.Identity.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? "，但來源品質有疑慮（SOURCE_QUALITY_DOWNGRADE），維持人工複核，不自動排除。"
                : "，足以排除。"));
        sb.Append(support.Count == 0
            ? "除姓名、國籍、性別等前提條件外，沒有任何佐證。"
            : "佐證：" + Join(support.Select(v => $"{GroupWords(v.Group)}（{CaseJson.Code(v.Group)}，強度 {CaseJson.Code(v.Strength)}{(v.Detail is null ? "" : "，" + Named(v.Detail))}）")) + "。");
        if (h.Identity.ReasonCodes.Contains(ReasonCodes.NoBilateralDirectIdentifier))
            sb.Append("雙方沒有可共同比對的直接識別資料（完整出生日期或證件）。");
        return sb.ToString();
    }

    // Advisory only: the final selection happens outside the system (docs/decisions.md#identity-and-identification).
    private static string Disposition(DispositionRecommendation d) =>
        (d.Recommendation is { } r
            ? $"第 22 條建議：{(r == Recommendation.OnList ? "列為名單對象" : "不列為名單對象")}（{CaseJson.Code(r)}；{Join(d.ReasonCodes.Select(Named))}），僅供參考。"
            : $"第 22 條無法給建議（{Join(d.ReasonCodes.Select(Named))}）。")
        + (d.PendingChecks.Count > 0 ? $"待查核（尚未執行）：{Join(d.PendingChecks.Select(Named))}。" : "");

    private static string Condition(SourceCondition c)
    {
        var parts = new List<string>();
        if (c.RiskCategories.Count > 0) parts.Add(Join(c.RiskCategories));
        if (c.LegalStage != LegalStage.Unknown || c.StageReaders is not null)
            parts.Add("法律階段 " + CaseJson.Code(c.LegalStage) + (c.LegalStageBasis is { } b ? $"（依據：{Named(b)}）" : ""));
        if (c.StageReaders is { } readers)
        {
            parts.Add("各讀取者：" + Join(readers.Select(r => (r.Item is { } item ? $"第 {item} 則新聞 " : "") + $"{r.Reader} {(r.Stage is { } s ? CaseJson.Code(s) : "回答缺值")}"
                + (r.Quote is { } q ? $"（引文「{q}」，{(r.QuoteInText == true ? "原文可查到" : "原文查無")}）" : ""))));
            foreach (var code in new[] { StageVote.ReadersDisagree, StageVote.ReaderNoAnswer })
                if (c.Status == ConditionStatus.Hit && c.ReasonCodes.Contains(code)) parts.Add(Named(code));
        }
        if (c.Status == ConditionStatus.Hit && c.ReasonCodes.Contains(SourceConditions.NewsItemsDiffer)) parts.Add(Named(SourceConditions.NewsItemsDiffer));
        if (c.Status != ConditionStatus.Hit) parts.Add("條件狀態 " + CaseJson.Code(c.Status) + (c.ReasonCodes.Count > 0 ? "，" + Join(c.ReasonCodes) : ""));
        return CaseJson.Code(c.Type) + (parts.Count > 0 ? $"（{string.Join("；", parts)}）" : "");
    }

    public static string Mask(string value) =>
        value.Length <= MaskKeptPrefix + MaskKeptSuffix
            ? new string('*', value.Length)
            : value[..MaskKeptPrefix] + new string('*', value.Length - MaskKeptPrefix - MaskKeptSuffix) + value[^MaskKeptSuffix..];

    private static string? Gender(Gender? g) => g switch { Shared.Gender.Male => "男", Shared.Gender.Female => "女", _ => null };

    private static string Join(IEnumerable<string> values) => string.Join("、", values);

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private static string OrMissing(string? s, string missing = "未提供") => string.IsNullOrEmpty(s) ? missing : s;
}
