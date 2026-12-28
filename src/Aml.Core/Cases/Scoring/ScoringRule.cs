using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using static Aml.Core.SharedKernel.EvidenceGroup;

namespace Aml.Core.Cases.Scoring;

public enum SourceKind { OfficialList, AllowlistedNews }

public sealed record ScoreItem(
    [property: Description("項目：身分為證據群組（DATE_OF_BIRTH …），名單條件為名單類型（PEP …），網頁人物為法律階段（INDICTED …；階段未知的非嫌疑人為名單類型）")] string Of,
    [property: Description("此項的代碼，見 /api/v1/codes；提案表不給分的項目（前提條件、無資料、否決本身的群組）為 null")] string? Code,
    [property: Description("分數，已乘來源可信度；不給分為 0")] decimal Points,
    [property: Description("值的來源種類：OFFICIAL_LIST、ALLOWLISTED_NEWS")] SourceKind Source,
    [property: Description("來源可信度（提案表），分數已乘上")] decimal Reliability,
    [property: Description("比對狀態；名單條件項為 null")] ComparisonStatus? Status = null,
    [property: Description("支持強度；名單條件項為 null")] Strength? Level = null,
    [property: Description("方向：前提、支持、不一致或中性；名單條件項為 null")] Direction? Direction = null,
    [property: Description("此項所依據的文件（與說明來源 sources 的 id 相同），證據帶有時才有")] IReadOnlyList<string>? Sources = null);

public sealed record IdentityScore(
    [property: Description("此組合的每一個證據群組一列，支持、不一致與無資料都列出")] IReadOnlyList<ScoreItem> Items,
    [property: Description("規則所做而分數未顯示的事，各以代碼列出，見 /api/v1/codes：作成結論的規則（直接相符、比對權重）、否決、上限與暫停註記；分數不因此改變")] IReadOnlyList<string> Applied,
    [property: Description("各項分數的總和")] decimal Total);

public sealed record ConditionScore(
    [property: Description("名單類型")] ListType Type,
    [property: Description("此條件的分數項目")] IReadOnlyList<ScoreItem> Items,
    [property: Description("適用的規則註記，以代碼列出")] IReadOnlyList<string> Applied,
    [property: Description("各項分數的總和")] decimal Total);

public sealed record EvidenceScore(
    [property: Description("說明：分數只說明證據，判定由規則作成")] string Note,
    [property: Description("身分的證據分數")] IdentityScore Identity,
    [property: Description("每一個名單條件的分數")] IReadOnlyList<ConditionScore> Conditions);

public static class ScoringPolicy
{
    public const string Version = "score-proposal-0.4";
    public const string Note = "分數完整說明這組比對的證據：每個證據群組一列，支持、不一致與無資料（0 分）都列出，並以代碼列出分數未顯示的規則註記（作成結論的規則、否決、上限與暫停）；"
        + "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。評分權重為提案，未經核准。";
    public const decimal Document = 40;
    public const decimal DobDay = 25;
    public const decimal DobMonth = 15;
    public const decimal DobYear = 8;
    public const decimal DobWithinTolerance = 8;
    public const decimal Association = 15;
    public const decimal OtherIdentifier = 5;
    public const decimal EntityIdentifier = 40;
    public const decimal DocumentConflict = -40;
    public const decimal StatedDifference = -8;
    public const decimal NativeNameConflict = -15;
    public const decimal ConditionBasis = 100;
    public const decimal UnmappedCategory = 40;

    public static readonly IReadOnlyDictionary<SourceKind, decimal> Reliability = new Dictionary<SourceKind, decimal>
    {
        [SourceKind.OfficialList] = 1m,
        [SourceKind.AllowlistedNews] = 0.6m,
    };

    public static readonly IReadOnlyDictionary<LegalStage, decimal> Stage = new Dictionary<LegalStage, decimal>
    {
        [LegalStage.Convicted] = 100,
        [LegalStage.Wanted] = 90,
        [LegalStage.Indicted] = 80,
        [LegalStage.Alleged] = 50,
        [LegalStage.Acquitted] = 10,
        [LegalStage.Dismissed] = 10,
    };
}

public static class ScoringRule
{
    public const string DobDay = "SCORE_DOB_DAY";
    public const string DobMonth = "SCORE_DOB_MONTH";
    public const string DobYear = "SCORE_DOB_YEAR";
    public const string Association = "SCORE_ASSOCIATION";
    public const string OtherIdentifierAgreement = "SCORE_OTHER_IDENTIFIER";
    public const string HeldPendingValidation = "SCORE_HELD_PENDING_VALIDATION";
    public const string CappedProfileConflict = "SCORE_CAPPED_PROFILE_CONFLICT";
    public const string CappedGenderConflict = "SCORE_CAPPED_GENDER_CONFLICT";
    public const string CappedNativeNameConflict = "SCORE_CAPPED_NATIVE_NAME_CONFLICT";
    public const string CappedNotesBirthDateConflict = "SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT";
    public const string CappedDeathBeforeAccountOpening = "SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING";
    public const string CappedDobCalendarYearPattern = "SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN";
    public const string CappedEntityRecord = "SCORE_CAPPED_ENTITY_RECORD";
    public const string ConditionBasis = "SCORE_CONDITION_BASIS";
    public const string ConditionStage = "SCORE_CONDITION_STAGE";
    public const string ConditionStageUnknown = "SCORE_CONDITION_STAGE_UNKNOWN";

    public static SourceKind RecordSource(ProfileKey key) => key.IsOfDocument ? SourceKind.AllowlistedNews : SourceKind.OfficialList;

    public static IdentityScore Identity(IdentityResult identity, bool entityRecord, SourceKind record = SourceKind.OfficialList)
    {
        var veto = identity.ExcludingGateRule();
        var items = identity.Evidence.Values.OrderBy(e => e.Group)
            .Select(e => veto is not null && e.Detail == veto ? Item(e, record) with { Code = null, Points = 0m } : Item(e, record)).ToList();
        if (veto is not null) return new(items, [veto], items.Sum(i => i.Points));
        string[] concluding = identity.IsConcluded() ? [identity.ReasonCodes[0]] : [];
        return new(items, [.. HeldHardConflict(identity), .. concluding, .. Caps(identity, entityRecord)], items.Sum(i => i.Points));
    }

    private static List<string> HeldHardConflict(IdentityResult identity) => identity.HardConflict is null ? [] : [.. identity.ReasonCodes, HeldPendingValidation];

    private static List<string> Caps(IdentityResult identity, bool entityRecord)
    {
        var evidence = identity.Evidence;
        var applied = new List<string>();
        bool Conflicts(EvidenceGroup group) => evidence.GetValueOrDefault(group)?.Status == ComparisonStatus.Conflict;
        if (entityRecord) applied.Add(CappedEntityRecord);
        if (Conflicts(IdentityDocument)) applied.Add(CappedProfileConflict);
        if (Conflicts(EvidenceGroup.Gender) || Conflicts(StatedGender)) applied.Add(CappedGenderConflict);
        if (NativeNames.In(evidence.GetValueOrDefault(Name)) && evidence.GetValueOrDefault(IdentityDocument)?.IsSupport != true) applied.Add(CappedNativeNameConflict);
        if (evidence.GetValueOrDefault(DateOfBirth).DiffersFromTheNotes()) applied.Add(CappedNotesBirthDateConflict);
        if (identity.RecordsDeathBeforeAccountOpening()) applied.Add(CappedDeathBeforeAccountOpening);
        if (evidence.GetValueOrDefault(DateOfBirth).IsAYearConversionApart()) applied.Add(CappedDobCalendarYearPattern);
        return applied;
    }

    private static ScoreItem Item(Evidence e, SourceKind record)
    {
        var (points, code) = Points(e);
        var source = e.Group is StatedAge or StatedBirthDate or StatedGender or TemporalRole ? SourceKind.AllowlistedNews : record;
        var reliability = ScoringPolicy.Reliability[source];
        return new(EnumCodes.Code(e.Group), code, points * reliability, source, reliability, e.Status, e.Strength, e.Direction, e.Sources);
    }

    private static (decimal Points, string? Code) Points(Evidence e) => (e.Group, e.Direction, e.Strength) switch
    {
        (IdentityDocument, Direction.Support, _) => (ScoringPolicy.Document, ReasonCodes.UniqueIdentifierAgreement),
        (IdentityDocument, Direction.Conflict, _) => (ScoringPolicy.DocumentConflict, ReasonCodes.DocumentIdentityConflict),
        (DateOfBirth, Direction.Support, _) when e.AgreesWithinTolerance() => (ScoringPolicy.DobWithinTolerance, ReasonCodes.DobAgreesWithinTolerance),
        (DateOfBirth, Direction.Support, Strength.High) => (ScoringPolicy.DobDay, DobDay),
        (DateOfBirth, Direction.Support, Strength.Medium) => (ScoringPolicy.DobMonth, DobMonth),
        (DateOfBirth, Direction.Support, _) => (ScoringPolicy.DobYear, DobYear),
        (Employment or CompanyAssociation or Relationship, Direction.Support, _) => (ScoringPolicy.Association, Association),
        (OtherIdentifier, Direction.Support, _) => (ScoringPolicy.OtherIdentifier, OtherIdentifierAgreement),
        (EntityIdentifier, Direction.Support, _) => (ScoringPolicy.EntityIdentifier, ReasonCodes.EntityIdentifierAgreement),
        (StatedBirthDate, Direction.Support, >= Strength.Medium) => (ScoringPolicy.DobMonth, ReasonCodes.NewsBirthDateAgrees),
        (StatedBirthDate, Direction.Support, _) => (ScoringPolicy.DobYear, ReasonCodes.NewsBirthDateAgrees),
        (StatedAge or StatedBirthDate, Direction.Conflict, _) => (ScoringPolicy.StatedDifference, e.Detail),
        (Name, _, _) when NativeNames.In(e) => (ScoringPolicy.NativeNameConflict, ReasonCodes.NativeNameConflict),
        _ => (0m, null),
    };

    public static ConditionScore Condition(SourceCondition condition) => condition.Basis switch
    {
        Cases.Conditions.ConditionBasis.DocumentReading => DocumentPerson(condition),
        Cases.Conditions.ConditionBasis.PageAssessment => PageFirm(condition),
        _ => ListCondition(condition),
    };

    private static ConditionScore DocumentPerson(SourceCondition condition)
    {
        var suspect = !condition.ReasonCodes.Contains(SourceConditions.DocumentPersonNotSuspect);
        var stageKnown = ScoringPolicy.Stage.TryGetValue(condition.LegalStage, out var points);
        if (suspect && !stageKnown) return StageUnknown(condition);
        var stageOrType = stageKnown ? EnumCodes.Code(condition.LegalStage) : EnumCodes.Code(condition.Type);
        var reliability = ScoringPolicy.Reliability[SourceKind.AllowlistedNews];
        return OneItem(condition, new(stageOrType, ConditionStage, (suspect ? points : 0) * reliability, SourceKind.AllowlistedNews, reliability));
    }

    private static ConditionScore PageFirm(SourceCondition condition) =>
        condition.Status == ConditionStatus.NotHit
            ? OneItem(condition, new(EnumCodes.Code(condition.Type), ConditionBasis, 0m, SourceKind.AllowlistedNews, ScoringPolicy.Reliability[SourceKind.AllowlistedNews]))
            : StageUnknown(condition);

    private static ConditionScore ListCondition(SourceCondition condition)
    {
        var unmapped = condition.Basis == Cases.Conditions.ConditionBasis.Unmapped;
        var (points, code) = condition.Status switch
        {
            ConditionStatus.Hit => (ScoringPolicy.ConditionBasis, ConditionBasis),
            ConditionStatus.NotHit => (0m, ConditionBasis),
            _ => (ScoringPolicy.UnmappedCategory, unmapped ? SourceConditions.UnmappedCategory : AssessmentPolicy.SourceConditionUnknown),
        };
        var reliability = ScoringPolicy.Reliability[SourceKind.OfficialList];
        return OneItem(condition, new(EnumCodes.Code(condition.Type), code, points * reliability, SourceKind.OfficialList, reliability));
    }

    private static ConditionScore OneItem(SourceCondition condition, ScoreItem item) => new(condition.Type, [item], [], item.Points);

    private static ConditionScore StageUnknown(SourceCondition condition) => new(condition.Type, [], [ConditionStageUnknown], 0m);
}
