using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.Cases.State;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Infra.Cases.Excel;

/// <summary>
/// One analysis revision of a Case as a workbook of twelve sheets, each one table that restates the stored revision and
/// adds nothing (docs/decisions.md#business-api-data-and-workbook): 說明 (the Case, lineage, quality and a data dictionary), 命中, 比對, 證據,
/// 證據分數 (the evidence score, scoring-rule.md#explanation), 來源, 新聞人物,
/// 新聞事件 (the news digest, docs/decisions.md#sources-and-list-types), 模型人物, 模型事件 (the news models), 變更 and 代碼.
/// The hit number joins the sheets. Without identifier values (the default) the workbook follows the summary views: no
/// IDENTIFIER field, no compared value and, of personal data, only names.
/// </summary>
public static partial class CaseWorkbook
{
    private const string Join = "；";

    /// <summary>The 證據分數 sheet's 問題 value of an identity row (catalogued, kind SCORE_SUBJECT).</summary>
    public const string IdentityRows = "IDENTITY";

    // pipeline-api-and-batch.md#result-labels
    private static readonly string ResultMeaning = $"{ResultLabels.Match}、{ResultLabels.NoMatch}或{ResultLabels.Review}：系統的結果，由人員確認，不是處置；"
        + $"身分不符或沒有候選名單（NO_HIT）與名單條件不成立（NOT_APPLICABLE）都是「{ResultLabels.NoMatch}」，由結果代碼區分";

    private sealed record Column(string Header, string Field, string Meaning, bool Identifying = false);

    /// <summary>Codes: the codes its worded cells carry (a result as 符合（HIT）), for the 代碼 sheet, since a worded cell is not a code.</summary>
    private sealed record Table(string Name, IReadOnlyList<Column> Columns, IEnumerable<IReadOnlyList<object?>> Rows, IEnumerable<string>? Codes = null);

    public static void Write(Stream output, CaseRecord c, AnalysisRecord revision, bool withIdentifierValues) =>
        Xlsx.Write(output, Sheets(c, revision, withIdentifierValues), revision.CreatedAt);

    public static IReadOnlyList<Sheet> Sheets(CaseRecord c, AnalysisRecord r, bool withIdentifierValues)
    {
        var hits = r.Explanation?.Hits ?? [];
        var tables = new[] { Hits(hits), Comparison(hits), Evidence(hits), Score(hits), Sources(hits), NewsPeople(hits), NewsEvents(hits), ModelEntities(hits), ModelEvents(hits), Changes(r.Explanation?.ChangesFromPreviousRevision) }
            .Select(t => Shown(t, withIdentifierValues)).ToList();
        // 說明 is written after 代碼 and names the Case result's code.
        var codes = Codes(tables.Append(new Table("", [], [], [Code(r.CaseResult)])));
        var about = About(c, r, withIdentifierValues, tables.Append(codes));
        return [.. new[] { about }.Concat(tables).Append(codes).Select(t => new Sheet(t.Name, [.. t.Columns.Select(col => col.Header)], [.. t.Rows]))];
    }

    // Drops the identifying columns, and their cells, unless identifier values were asked for.
    private static Table Shown(Table t, bool withIdentifierValues)
    {
        if (withIdentifierValues) return t;
        var keep = t.Columns.Select((col, i) => (col, i)).Where(x => !x.col.Identifying).Select(x => x.i).ToList();
        return t with { Columns = [.. keep.Select(i => t.Columns[i])], Rows = t.Rows.Select(row => (IReadOnlyList<object?>)[.. keep.Select(i => row[i])]) };
    }

    private static Table Hits(IReadOnlyList<HitExplanation> hits) => new("命中",
    [
        new("命中編號", "hitNumber", "hit 編號，各工作表以此對應"),
        new("受檢對象", "screenedSubject", "客戶或關聯人（關係）與姓名", Identifying: true),
        new("名單編號", "profileId", "名單編號"),
        new("名單鍵", "profileKey", "名單鍵（DJ:<名單編號>）"),
        new("名單名稱", "profileName", "名單主要姓名"),
        new("命中的姓名", "matchedNames", "疑似名單表中命中的姓名", Identifying: true),
        new("名單類別", "sourceCategories", "名單類別／子類別"),
        new("RCA", "isRca", "疑似名單表標示 Is RCA? = YES"),
        new("附新聞", "attachedNews", "是否附有新聞"),
        new("名單條件", "sourceConditions[status=HIT].type", "狀態為 HIT 的名單條件"),
        new("身分判斷", "identityDecision", "系統身分判斷"),
        new("第三階段列號", "stage3Row", "第三階段決策表列號（1～6）"),
        new("硬衝突", "hardConflict", "第一階段硬衝突代碼"),
        new("身分理由碼", "reasonCodes", "身分判斷的理由碼"),
        new("結果", "pairResult", ResultMeaning),
        new("結果代碼", "pairResult", "此組合結果的代碼"),
        new("複核優先序", "reviewPriority", "複核優先序"),
        new("對外理由碼", "pairReasonCodes", "對外結果的理由碼"),
        new("第 22 條建議", "disposition.recommendation", "第 22 條建議，僅供參考"),
        new("第 22 條理由碼", "disposition.reasonCodes", "第 22 條理由碼"),
        new("待查核事項", "disposition.pendingChecks", "尚未執行的查核事項"),
        new("資料品質", "dataQualityFindings", "資料品質 finding"),
        new("無法比對項目", "unknownFields", "缺值或不確定的比對項目"),
        new("若條件改變", "wouldChangeIf[].text", "若證件或完整出生日期可比對，身分判斷會移到哪一列；不代表對外結果"),
        new("摘要：內部資料", "summary.internalData", "受檢對象的姓名、出生日期、國籍、性別與證件是否提供", Identifying: true),
        new("摘要：外部資料", "summary.externalData", "名單類別、條件、出生日期、國籍、性別與新聞，[S#] 引用來源工作表", Identifying: true),
        new("摘要：相符與差異", "summary.agreementsAndDifferences", "相符、衝突與無法比對的項目"),
        new("摘要：關鍵佐證或缺口", "summary.keyEvidenceOrGaps", "關鍵佐證或缺口"),
        new("摘要：結論", "summary.conclusion", "身分判斷、對外結果、理由碼與第 22 條建議"),
        new("新聞摘要", "newsDigest.summary", "附加新聞的人物與事件，依固定句型組成，逐句換行；[S#] 引用來源工作表，細節見新聞人物、新聞事件", Identifying: true),
        new("證據分數：身分合計", "evidenceScore.identity.total", "身分各項證據分數的總和，各項見證據分數工作表；只說明證據，不判定"),
        new("證據分數：註記", "evidenceScore.identity.applied / conditions[].applied", "規則所做而分數未顯示的事的代碼：作成結論的規則、否決、上限與暫停註記；不是判定"),
    ], hits.Select(h => (IReadOnlyList<object?>)
    [
        h.HitNumber, h.ScreenedSubject, h.ProfileId, h.ProfileKey.ToString(), h.ProfileName, Joined(h.MatchedNames), Joined(h.SourceCategories),
        YesNo(h.IsRca), YesNo(h.AttachedNews), Joined(h.SourceConditions.Where(s => s.Status == ConditionStatus.Hit).Select(s => Code(s.Type))),
        Code(h.IdentityDecision), h.Stage3Row, h.HardConflict, Joined(h.ReasonCodes), ResultLabels.Of(h.PairResult), Code(h.PairResult), h.ReviewPriority is { } p ? Code(p) : null,
        Joined(h.PairReasonCodes), h.Disposition.Recommendation is { } d ? Code(d) : null, Joined(h.Disposition.ReasonCodes), Joined(h.Disposition.PendingChecks),
        Joined(h.DataQualityFindings), Joined(h.UnknownFields), Joined(h.WouldChangeIf.Select(w => w.Text)),
        h.Summary.InternalData, h.Summary.ExternalData, h.Summary.AgreementsAndDifferences, h.Summary.KeyEvidenceOrGaps, h.Summary.Conclusion,
        h.NewsDigest is null ? null : string.Join("\n", h.AllNewsDigests.SelectMany(n => n.Summary)),
        h.EvidenceScore?.Identity.Total,
        h.EvidenceScore is { } score ? Joined(score.Identity.Applied.Concat(score.Conditions.SelectMany(c => c.Applied)).Distinct()) : null,
    ]));

    private static Table Comparison(IReadOnlyList<HitExplanation> hits) => new("比對",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("比對項目", "comparison[].field", "固定順序：中文姓名、英文姓名、國籍／所在地國家、年齡（出生日期）、性別、證件號碼／統編、地址、職業／任職機構、其他可識別身分資訊"),
        new("受檢對象的值", "comparison[].subjectValue", "受檢對象的值；證件與參考號碼已遮罩", Identifying: true),
        new("名單的值", "comparison[].profileValue", "名單的值；證件已遮罩", Identifying: true),
        new("比對狀態", "comparison[].status", "比對狀態"),
        new("差異碼", "comparison[].difference", "差異代碼，多個以「；」連接"),
        new("備註", "comparison[].note", "給複核人員的說明文字", Identifying: true),
    ], hits.SelectMany(h => h.Comparison.Select(row => (IReadOnlyList<object?>)
        [h.HitNumber, row.Field, row.SubjectValue, row.ProfileValue, Code(row.Status), row.Difference, row.Note])));

    private static Table Evidence(IReadOnlyList<HitExplanation> hits) => new("證據",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("證據群組", "support[] / conflicts[].group", "證據群組"),
        new("方向", "direction", "前提、支持、衝突或中性"),
        new("比對狀態", "status", "比對狀態"),
        new("強度", "strength", "支持強度（UNIQUE > HIGH > MEDIUM > LOW > NONE）"),
        new("細節代碼", "detail", "細節代碼"),
        new("說明", "note", "給複核人員的說明文字", Identifying: true),
    ], hits.SelectMany(h => h.Support.Concat(h.Conflicts).Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, Code(e.Group), Code(e.Direction), Code(e.Status), Code(e.Strength), e.Detail, e.Note])));

    // The evidence score (scoring-rule.md#explanation): one row per item, identity then each condition; it decides nothing.
    private static Table Score(IReadOnlyList<HitExplanation> hits) => new("證據分數",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("問題", "evidenceScore.identity / conditions[].type", "IDENTITY（身分）或名單類型（名單條件）"),
        new("項目", "items[].of", "證據群組、名單類型或法律階段"),
        new("方向", "items[].direction", "前提、支持、衝突或中性"),
        new("比對狀態", "items[].status", "比對狀態；缺值也列出"),
        new("強度", "items[].level", "支持強度"),
        new("代碼", "items[].code", "此項的代碼；不給分的項目為空白"),
        new("來源種類", "items[].source", "值的來源種類"),
        new("可信度", "items[].reliability", "來源可信度（提案表）"),
        new("分數", "items[].points", "分數，已乘來源可信度；只說明證據，不判定"),
        new("依據文件", "items[].sources", "此項所依據的文件，對應來源工作表的來源編號"),
    ], hits.Where(h => h.EvidenceScore is not null).SelectMany(h =>
        h.EvidenceScore!.Identity.Items.Select(i => (Of: IdentityRows, Item: i))
            .Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Items.Select(i => (Of: Code(c.Type), Item: i))))
            .Select(x => (IReadOnlyList<object?>)
            [
                h.HitNumber, x.Of, x.Item.Of, x.Item.Direction is { } d ? Code(d) : null, x.Item.Status is { } s ? Code(s) : null,
                x.Item.Level is { } l ? Code(l) : null, x.Item.Code, Code(x.Item.Source), x.Item.Reliability, x.Item.Points, Joined(x.Item.Sources ?? []),
            ])));

    private static Table Sources(IReadOnlyList<HitExplanation> hits) => new("來源",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("引用編號", "sources[].ref", "摘要中以 [S#] 引用"),
        new("來源編號", "sources[].id", "來源編號"),
        new("名稱", "sources[].name", "來源名稱或新聞出處與標題", Identifying: true),
        new("網址", "sources[].url", "來源網址", Identifying: true),
        new("發布日期", "sources[].publishedOn", "發布日期"),
        new("取得日期", "sources[].retrievedOn", "取得日期"),
        new("用途", "sources[].usedFor", "PROFILE_RECORD、LEGAL_STAGE 或 CONTEXT"),
        new("附於名單", "sources[].attachedToProfile", "是否附於名單"),
    ], hits.SelectMany(h => h.Sources.Select(s => (IReadOnlyList<object?>)
        [h.HitNumber, s.Ref, s.Id, s.Name, s.Url, s.PublishedOn, s.RetrievedOn, s.UsedFor, YesNo(s.AttachedToProfile)])));

    private static Table Changes(IReadOnlyList<PairChange>? changes) => new("變更",
    [
        new("變更種類", "changesFromPreviousRevision[].kind", "與前一個生效 revision 相比：ADDED、REMOVED、RESULT_CHANGED、IDENTITY_CHANGED 或 REASONS_CHANGED"),
        new("名單編號", "profileId", "名單編號"),
        new("名單鍵", "profileKey", "名單鍵"),
        new("變更前", "from", "變更前；結果寫成結果標示（代碼）"),
        new("變更後", "to", "變更後；結果寫成結果標示（代碼）"),
    ], (changes ?? []).Select(ch => (IReadOnlyList<object?>)[Code(ch.Kind), ch.ProfileId, ch.ProfileKey.ToString(), Changed(ch, ch.From), Changed(ch, ch.To)]),
        (changes ?? []).SelectMany(ch => new[] { RevisionChanges.Result(ch, ch.From), RevisionChanges.Result(ch, ch.To) }).OfType<ScreeningAssessment>().Select(r => Code(r)));

    // A result is worded like every result (ResultLabels), its code kept in brackets; any other value as it is.
    private static string? Changed(PairChange ch, string? value) =>
        RevisionChanges.Result(ch, value) is { } result ? $"{ResultLabels.Of(result)}（{value}）" : value;

    // Every catalogued code the other sheets show, a value joined with "；" (or "," in a change) read as several codes, and
    // the codes a table's worded cells carry.
    private static Table Codes(IEnumerable<Table> tables)
    {
        var used = tables.SelectMany(t => t.Rows.SelectMany(row => row).OfType<string>().SelectMany(v => v.Split(['；', ','])).Concat(t.Codes ?? []))
            .Select(CodeCatalog.Find).OfType<CodeEntry>()
            .DistinctBy(e => e.Code).OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal).ToList();
        return new("代碼",
        [
            new("代碼", "code", "代碼（/api/codes/{code}）"),
            new("類別", "kind", "代碼類別"),
            new("中文名稱", "name", "中文名稱"),
            new("說明", "description", "一行說明"),
        ], used.Select(e => (IReadOnlyList<object?>)[e.Code, e.Kind, e.Name, e.Description]));
    }

    private static Table About(CaseRecord c, AnalysisRecord r, bool withIdentifierValues, IEnumerable<Table> tables)
    {
        var rows = CaseItems(c, r, withIdentifierValues);
        if (r.Lineage is { } l) rows.AddRange(LineageItems(l));
        if (r.Quality is { } q) rows.AddRange(QualityItems(q));
        // The evidence score sheet's own note, where a reader of that sheet looks for what it means.
        rows.Add(Item("工作表", "證據分數", ScoringRule.Note));
        rows.AddRange(tables.SelectMany(t => t.Columns.Select(col => Item("欄位", $"{t.Name}．{col.Header}", $"{col.Field}：{col.Meaning}"))));
        return new("說明", [new("類別", "", ""), new("項目", "", ""), new("值", "", "")], rows);
    }

    private static IReadOnlyList<object?> Item(string group, string name, object? value) => [group, name, value];

    private static List<IReadOnlyList<object?>> CaseItems(CaseRecord c, AnalysisRecord r, bool withIdentifierValues) =>
        [
            Item("案件", "案件編號", c.CaseId),
            Item("案件", "受檢對象參考碼", c.SubjectRef),
            Item("案件", "觸發事件編號", c.TriggerEventId),
            Item("案件", "案件狀態", Code(c.Status)),
            Item("案件", "revision", r.Revision),
            Item("案件", "生效 revision", c.EffectiveRevision),
            Item("案件", "分析時間（UTC）", r.CreatedAt),
            Item("案件", "結果", ResultLabels.Of(r.CaseResult)),
            Item("案件", "結果代碼", Code(r.CaseResult)),
            // The case conclusion speaks of the effective revision; another revision only says which one is effective.
            Item("案件", "結論", r.Revision == c.EffectiveRevision ? CaseViews.Summary(c, r).Conclusion
                : $"此 revision 不是生效 revision；{(c.EffectiveRevision is { } e ? $"生效 revision 為 {e}" : "尚無生效 revision")}"),
            Item("案件", "無法評估的名單", Joined(r.Result.NotEvaluatedProfiles.Select(k => k.ToString()))),
            Item("案件", "內容", withIdentifierValues
                ? "完整：含識別值與比對值，依個人資料規定保管"
                : "摘要：不含識別值與比對值，個人資料只含姓名"),
            Item("案件", "與前一生效 revision 的變更", r.Explanation?.ChangesFromPreviousRevision is { } changes ? $"{changes.Count} 項，見「變更」" : "第一次分析，無前一個生效 revision"),
        ];

    private static IEnumerable<IReadOnlyList<object?>> LineageItems(AnalysisLineage l)
    {
        foreach (var f in l.InputFiles) yield return Item("沿革", $"輸入檔 {f.Name}", f.Sha256);
        foreach (var p in l.Profiles)
            yield return Item("沿革", $"名單 {p.ProfileId}", $"{p.Origin}{(p.ListVersion is { } v ? $" 第 {v} 版" : "")}{(p.ContentHash is { } h ? $"，內容雜湊 {h}" : "")}");
        yield return Item("沿革", "名單條件規則版本", l.SourcePolicyVersion);
        yield return Item("沿革", "代碼字典版本", l.CodeCatalogVersion);
        yield return Item("沿革", "儲存格式版本", l.SchemaVersion);
        yield return Item("沿革", "應用程式版本", l.AppVersion);
        yield return Item("沿革", "分析基準日", l.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (l.NewsModelVersion is { } model) yield return Item("沿革", "新聞模型版本", model);
        if (l.ScorePolicyVersion is { } score) yield return Item("沿革", "評分規則版本（證據分數，提案未核准）", score);
        // Named by its statistics file, not by the country code: a country code is also a customer's value, kept out of the default view.
        foreach (var n in l.NameFrequency ?? [])
            yield return Item("沿革", $"姓名統計 {n.Source}", string.Create(CultureInfo.InvariantCulture, $"倍數 {n.DependenceFactor}，同名同姓上限 {n.MaxNamesakes}"));
    }

    private static IEnumerable<IReadOnlyList<object?>> QualityItems(AnalysisQuality q) =>
    [
        Item("品質", "hit 數", q.Hits),
        Item("品質", "比對格數", q.ComparisonCells),
        Item("品質", "缺值格數", q.MissingCells),
        Item("品質", "不確定格數", q.UncertainCells),
        Item("品質", "衝突格數", q.ConflictCells),
        Item("品質", "缺值率", q.MissingRate),
        Item("品質", "不確定率", q.UncertainRate),
        Item("品質", "衝突率", q.ConflictRate),
        Item("品質", "無法評估的名單數", q.NotEvaluatedProfiles),
        .. q.FindingCounts.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Item("品質", $"finding {f.Key}", f.Value)),
    ];

    private static string? Joined(IEnumerable<string> values) => string.Join(Join, values) is { Length: > 0 } s ? s : null;

    private static string YesNo(bool value) => value ? "是" : "否";
}
