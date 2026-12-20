using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    // pipeline-api-and-batch.md#result-labels
    private static readonly string ResultMeaning = $"{ResultLabels.Match}、{ResultLabels.NoMatch}或{ResultLabels.Review}：系統的結果，由人員確認，不是處置；"
        + $"身分不符或沒有候選名單（NO_HIT）與名單條件不成立（NOT_APPLICABLE）都是「{ResultLabels.NoMatch}」，由結果代碼區分；"
        + $"傾向不符合的待審核（{AssessmentPolicy.ReviewLeansNoMatch}）是「{ResultLabels.ReviewLeaningNoMatch}」，結果代碼仍為 REVIEW";

    private static ReportTable Hits(IReadOnlyList<HitExplanation> hits) => new("命中",
    [
        new("命中編號", "hitNumber", "hit 編號，各表以此對應"),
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
        new("複核優先序", "reviewPriority", "複核優先序，寫成名稱（代碼）"),
        new("對外理由碼", "pairReasonCodes", "對外結果的理由碼"),
        new("第 22 條建議", "disposition.recommendation", "第 22 條建議，僅供參考"),
        new("第 22 條理由碼", "disposition.reasonCodes", "第 22 條理由碼"),
        new("待查核事項", "disposition.pendingChecks", "尚未執行的查核事項"),
        new("資料品質", "dataQualityFindings", "資料品質 finding"),
        new("無法比對項目", "unknownFields", $"{NoData}或{CatalogName(ComparisonStatus.Uncertain)}的比對項目"),
        new("若條件改變", "wouldChangeIf[].text", "若證件或完整出生日期可比對，身分判斷會移到哪一列；不代表對外結果"),
        new("摘要：內部資料", "summary.internalData", "受檢對象的姓名、出生日期、國籍、性別與證件是否提供", Identifying: true),
        new("摘要：外部資料", "summary.externalData", "名單類別、條件、出生日期、國籍、性別與新聞，[S#] 引用來源表", Identifying: true),
        new("摘要：相符與差異", "summary.agreementsAndDifferences", $"相符、{CatalogName(ComparisonStatus.Conflict)}與無法比對的項目", Identifying: true),
        new("摘要：關鍵佐證或缺口", "summary.keyEvidenceOrGaps", "關鍵佐證或缺口", Identifying: true),
        new("摘要：結論", "summary.conclusion", "身分判斷、對外結果、理由碼與第 22 條建議", Identifying: true),
        new("新聞摘要", "newsDigest.summary", "附加新聞的人物與事件，依固定句型組成，逐句換行；[S#] 引用來源表，細節見新聞人物、新聞事件", Identifying: true),
        new("證據分數：身分合計", "evidenceScore.identity.total", "身分各項證據分數的總和，各項見證據分數表；只說明證據，不判定"),
        new("證據分數：註記", "evidenceScore.identity.applied / conditions[].applied", "規則所做而分數未顯示的事的代碼：作成結論的規則、否決、上限與暫停註記；不是判定"),
    ], hits.Select(h => (IReadOnlyList<object?>)
    [
        h.HitNumber, h.ScreenedSubject, h.ProfileId, h.ProfileKey.ToString(), h.ProfileName, Joined(h.MatchedNames), Joined(h.SourceCategories),
        YesNo(h.IsRca), YesNo(h.AttachedNews), Joined(h.SourceConditions.Where(s => s.Status == ConditionStatus.Hit).Select(s => Code(s.Type))),
        Code(h.IdentityDecision), h.Stage3Row, h.HardConflict, Joined(h.ReasonCodes), ResultLabels.Of(h.PairResult, h.LeansNoMatch), Code(h.PairResult), h.ReviewPriority is { } p ? Worded(p) : null,
        Joined(h.PairReasonCodes), h.Disposition.Recommendation is { } d ? Code(d) : null, Joined(h.Disposition.ReasonCodes), Joined(h.Disposition.PendingChecks),
        Joined(h.DataQualityFindings), Joined(h.UnknownFields), Joined(h.WouldChangeIf.Select(w => w.Text)),
        h.Summary.InternalData, h.Summary.ExternalData, h.Summary.AgreementsAndDifferences, h.Summary.KeyEvidenceOrGaps, h.Summary.Conclusion,
        h.NewsDigest is null ? null : string.Join("\n", h.AllNewsDigests().SelectMany(n => n.Summary)),
        h.EvidenceScore?.Identity.Total,
        h.EvidenceScore is { } score ? Joined(score.Identity.Applied.Concat(score.Conditions.SelectMany(c => c.Applied)).Distinct()) : null,
    ]), hits.SelectMany(h => new[] { ("身分判斷", CodeCatalog.Find(h.IdentityDecision)), ("結果代碼", CodeCatalog.Find(h.PairResult)),
        ("複核優先序", h.ReviewPriority is { } p ? CodeCatalog.Find(p) : null), ("第 22 條建議", h.Disposition.Recommendation is { } d ? CodeCatalog.Find(d) : null) }));

    private static ReportTable Comparison(IReadOnlyList<HitExplanation> hits) => new("比對",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("比對項目", "comparison[].field", "固定順序：中文姓名、英文姓名、國籍／所在地國家、年齡（出生日期）、性別、證件號碼／統編、地址、職業／任職機構、其他可識別身分資訊"),
        new("受檢對象的值", "comparison[].subjectValue", $"受檢對象的值；證件與參考號碼已遮罩；沒有值寫「{NoData}」", Identifying: true),
        new("名單的值", "comparison[].profileValue", $"名單的值；證件已遮罩；沒有值寫「{NoData}」", Identifying: true),
        new("比對狀態", "comparison[].status", "比對狀態，寫成名稱（代碼）"),
        new("差異碼", "comparison[].difference", "差異代碼，多個以「；」連接"),
        new("備註", "comparison[].note", "給複核人員的說明文字", Identifying: true),
    ], hits.SelectMany(h => h.Comparison.Select(row => (IReadOnlyList<object?>)
        [h.HitNumber, row.Field, row.SubjectValue ?? NoData, row.ProfileValue ?? NoData, Worded(row.Status), row.Difference, row.Note])),
        hits.SelectMany(h => h.Comparison.Select(row => ("比對狀態", CodeCatalog.Find(row.Status)))));

    private static ReportTable Evidence(IReadOnlyList<HitExplanation> hits) => new("證據",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("證據群組", "support[] / conflicts[].group", "證據群組"),
        new("方向", "direction", $"{Directions}，寫成名稱（代碼）"),
        new("比對狀態", "status", "比對狀態，寫成名稱（代碼）"),
        new("強度", "strength", $"支持強度，寫成名稱（代碼）：{string.Join(" > ", Enum.GetValues<Strength>().Reverse().Select(CatalogName))}"),
        new("細節代碼", "detail", "細節代碼"),
        new("說明", "note", "給複核人員的說明文字", Identifying: true),
    ], hits.SelectMany(h => EvidenceOf(h).Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, Code(e.Group), Worded(e.Direction), Worded(e.Status), Worded(e.Strength), e.Detail, e.Note])),
        hits.SelectMany(h => EvidenceOf(h).SelectMany(e => new[]
        {
            ("證據群組", CodeCatalog.Find(e.Group)), ("方向", CodeCatalog.Find(e.Direction)), ("比對狀態", CodeCatalog.Find(e.Status)), ("強度", CodeCatalog.Find(e.Strength)),
        })));

    private static IEnumerable<SharedKernel.Evidence> EvidenceOf(HitExplanation h) => h.Support.Concat(h.Conflicts);

    // The evidence score (scoring-rule.md#explanation): one row per item, identity then each condition; it decides nothing.
    private static ReportTable Score(IReadOnlyList<HitExplanation> hits) => new("證據分數",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("問題", "evidenceScore.identity / conditions[].type", "IDENTITY（身分）或名單類型（名單條件）"),
        new("項目", "items[].of", "證據群組、名單類型或法律階段"),
        new("方向", "items[].direction", $"{Directions}，寫成名稱（代碼）"),
        new("比對狀態", "items[].status", $"比對狀態，寫成名稱（代碼）；{NoData}也列出"),
        new("強度", "items[].level", "支持強度，寫成名稱（代碼）"),
        new("代碼", "items[].code", "此項的代碼；不給分的項目為空白"),
        new("來源種類", "items[].source", "值的來源種類"),
        new("可信度", "items[].reliability", "來源可信度（提案表）"),
        new("分數", "items[].points", "分數，已乘來源可信度；只說明證據，不判定"),
        new("依據文件", "items[].sources", "此項所依據的文件，對應來源表的來源編號"),
    ], hits.Where(h => h.EvidenceScore is not null).SelectMany(h =>
        h.EvidenceScore!.Identity.Items.Select(i => (Of: IdentityRows, Item: i))
            .Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Items.Select(i => (Of: Code(c.Type), Item: i))))
            .Select(x => (IReadOnlyList<object?>)
            [
                h.HitNumber, x.Of, x.Item.Of, x.Item.Direction is { } d ? Worded(d) : null, x.Item.Status is { } s ? Worded(s) : null,
                x.Item.Level is { } l ? Worded(l) : null, x.Item.Code, Code(x.Item.Source), x.Item.Reliability, x.Item.Points, Joined(x.Item.Sources ?? []),
            ])),
        hits.SelectMany(h => h.EvidenceScore?.Identity.Items.Concat(h.EvidenceScore.Conditions.SelectMany(c => c.Items)) ?? [])
            .SelectMany(i => new[] { ("項目", TryParseCode<EvidenceGroup>(i.Of, out var g) ? CodeCatalog.Find(g) : null),
                ("方向", i.Direction is { } d ? CodeCatalog.Find(d) : null), ("比對狀態", i.Status is { } s ? CodeCatalog.Find(s) : null),
                ("強度", i.Level is { } l ? CodeCatalog.Find(l) : null) }));

    private static ReportTable Sources(IReadOnlyList<HitExplanation> hits) => new("來源",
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
}
