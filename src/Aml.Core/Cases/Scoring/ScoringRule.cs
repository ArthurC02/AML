using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EvidenceGroup;

namespace Aml.Core.Cases.Scoring;

public enum SourceKind { OfficialList, CourtJudgment, PressRelease, AllowlistedNews }

public sealed record ScoreItem(
    [property: Description("項目：身分為證據群組（DATE_OF_BIRTH …），名單條件為名單類型（PEP …），網頁人物為法律階段（INDICTED …）")] string Of,
    [property: Description("此項的代碼，見 /api/v1/codes；提案表不給分的項目（前提條件、無資料、否決本身的群組）為 null")] string? Code,
    [property: Description("分數，已乘來源可信度；不給分為 0")] decimal Points,
    [property: Description("值的來源種類：OFFICIAL_LIST、COURT_JUDGMENT、PRESS_RELEASE、ALLOWLISTED_NEWS")] SourceKind Source,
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

/// <summary>The complete account of a hit's evidence for the reader; it concludes nothing (docs/feature/scoring-rule.md#explanation).</summary>
public sealed record EvidenceScore(
    [property: Description("說明：分數只說明證據，判定由規則作成")] string Note,
    [property: Description("評分規則版本")] string PolicyVersion,
    [property: Description("評分規則的核准狀態：PROPOSED（提案，未核准）")] string Approval,
    [property: Description("身分的證據分數")] IdentityScore Identity,
    [property: Description("每一個名單條件的分數")] IReadOnlyList<ConditionScore> Conditions);

/// <summary>docs/feature/scoring-rule.md#proposal-table: proposed, not approved by the user.</summary>
public sealed record ScoringPolicy
{
    public static readonly ScoringPolicy Proposed = new();

    public const string ProposedApproval = "PROPOSED";

    public string Version { get; init; } = "score-proposal-0.4";
    public string Approval { get; init; } = ProposedApproval;
    public decimal Document { get; init; } = 40;
    public decimal DobDay { get; init; } = 25;
    public decimal DobMonth { get; init; } = 15;
    public decimal DobYear { get; init; } = 8;
    public decimal DobWithinTolerance { get; init; } = 8;
    public decimal AddressHouseNumber { get; init; } = 15;
    public decimal AddressDistrict { get; init; } = 5;
    public decimal Association { get; init; } = 15;
    public decimal OtherIdentifier { get; init; } = 5;
    public decimal EntityIdentifier { get; init; } = 40;
    public decimal DocumentConflict { get; init; } = -40;
    public decimal StatedDifference { get; init; } = -8;
    public decimal NativeNameConflict { get; init; } = -15;
    public decimal ConditionBasis { get; init; } = 100;
    public decimal UnmappedCategory { get; init; } = 40;

    public IReadOnlyDictionary<SourceKind, decimal> Reliability { get; init; } = new Dictionary<SourceKind, decimal>
    {
        [SourceKind.OfficialList] = 1m,
        [SourceKind.CourtJudgment] = 1m,
        [SourceKind.PressRelease] = 0.8m,
        [SourceKind.AllowlistedNews] = 0.6m,
    };

    public IReadOnlyDictionary<LegalStage, decimal> Stage { get; init; } = new Dictionary<LegalStage, decimal>
    {
        [LegalStage.Convicted] = 100,
        [LegalStage.Wanted] = 90,
        [LegalStage.Indicted] = 80,
        [LegalStage.Alleged] = 50,
        [LegalStage.Acquitted] = 10,
        [LegalStage.Dismissed] = 10,
    };
}

/// <summary>It decides nothing: no deciding code reads it (the build's AML0012; user, 2026-12-07).</summary>
public static class ScoringRule
{
    public const string DobDay = "SCORE_DOB_DAY";
    public const string DobMonth = "SCORE_DOB_MONTH";
    public const string DobYear = "SCORE_DOB_YEAR";
    public const string Address = "SCORE_ADDRESS";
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

    private static readonly string[] Concluding =
        [DirectDocumentMatch.Reason, DirectNameBirthMatch.Reason, DirectDocumentBirthMatch.Reason, ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.FsWeightMatch, ReasonCodes.FsWeightNoMatch];

    public const string Note = "分數完整說明這組比對的證據：每個證據群組一列，支持、不一致與無資料（0 分）都列出，並以代碼列出分數未顯示的規則註記（作成結論的規則、否決、上限與暫停）；"
        + "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。評分權重為提案，未經核准。";

    /// <param name="fromPage">A person read from a received page: its own fields count at the news factor.</param>
    public static EvidenceScore Account(IdentityResult identity, IReadOnlyList<SourceCondition> conditions, bool entityRecord, bool fromPage, ScoringPolicy? policy = null)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        var record = fromPage ? SourceKind.AllowlistedNews : SourceKind.OfficialList;
        return new(Note, p.Version, p.Approval, Identity(identity, entityRecord, p, record), [.. conditions.Select(c => Condition(c, p))]);
    }

    /// <summary>A validated hard conflict is listed alone; a pending or downgraded one with <see cref="HeldPendingValidation"/> and the caps.</summary>
    public static IdentityScore Identity(IdentityResult r, bool entityRecord, ScoringPolicy? policy = null,
        SourceKind record = SourceKind.OfficialList, SourceKind text = SourceKind.AllowlistedNews)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        var e = r.Evidence;
        var veto = r.Decision == IdentityDecision.NoMatch ? r.HardConflict : null;
        // A veto's own group, the one whose evidence carries its code, is a row at 0 (docs/feature/scoring-rule.md#how-todays-pieces-map).
        var items = e.Values.OrderBy(v => v.Group)
            .Select(v => veto is not null && v.Detail == veto ? Item(v, p, record, text) with { Code = null, Points = 0m } : Item(v, p, record, text)).ToList();
        if (veto is not null) return new(items, new List<string> { veto }, items.Sum(i => i.Points));
        // The concluding rule is named: its points alone may look small or large.
        IEnumerable<string> concluding = r.Decision is IdentityDecision.Match or IdentityDecision.NoMatch ? r.ReasonCodes.Where(Concluding.Contains) : [];
        return new(items, [.. HeldHardConflict(r), .. concluding, .. Caps(r, entityRecord)], items.Sum(i => i.Points));
    }

    private static List<string> HeldHardConflict(IdentityResult r) =>
        r.HardConflict is { } hard ? [hard, .. r.ReasonCodes.Where(c => c == ReasonCodes.SourceQualityDowngrade), HeldPendingValidation] : [];

    private static List<string> Caps(IdentityResult r, bool entityRecord)
    {
        var e = r.Evidence;
        var applied = new List<string>();
        bool Is(EvidenceGroup g, ComparisonStatus s) => e.GetValueOrDefault(g)?.Status == s;
        if (entityRecord) applied.Add(CappedEntityRecord);
        if (Is(Document, ComparisonStatus.Conflict)) applied.Add(CappedProfileConflict);
        if (Is(EvidenceGroup.Gender, ComparisonStatus.Conflict) || Is(StatedGender, ComparisonStatus.Conflict)) applied.Add(CappedGenderConflict);
        // As stage 3: an agreeing document keeps its row (row 2), the conflict then only listed as its item.
        if (NativeNames.In(e.GetValueOrDefault(Name)) && e.GetValueOrDefault(Document)?.IsSupport != true) applied.Add(CappedNativeNameConflict);
        if (EvidenceBuilder.NotesBirthDiffers(e)) applied.Add(CappedNotesBirthDateConflict);
        if (r.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)) applied.Add(CappedDeathBeforeAccountOpening);
        if (EvidenceBuilder.CalendarYearPattern(e)) applied.Add(CappedDobCalendarYearPattern);
        return applied;
    }

    // A DOB conflict is a veto outside the sum. AGE_IMPLAUSIBLE_AT_DOCUMENT gives 0: a weight for it would be a new
    // unapproved weight, and it is a hint for the reviewer, not evidence to sum.
    private static ScoreItem Item(Evidence v, ScoringPolicy p, SourceKind field, SourceKind news)
    {
        (decimal Points, string? Code, SourceKind Source) x = (v.Group, v.Direction, v.Strength) switch
        {
            (Document, Direction.Support, _) => (p.Document, ReasonCodes.UniqueIdentifierAgreement, field),
            (Document, Direction.Conflict, _) => (p.DocumentConflict, ReasonCodes.DocumentIdentityConflict, field),
            (DateOfBirth, Direction.Support, _) when v.Detail == ReasonCodes.DobAgreesWithinTolerance => (p.DobWithinTolerance, ReasonCodes.DobAgreesWithinTolerance, field),
            (DateOfBirth, Direction.Support, Strength.High) => (p.DobDay, DobDay, field),
            (DateOfBirth, Direction.Support, Strength.Medium) => (p.DobMonth, DobMonth, field),
            (DateOfBirth, Direction.Support, _) => (p.DobYear, DobYear, field),
            (EvidenceGroup.Address, Direction.Support, >= Strength.Medium) => (p.AddressHouseNumber, Address, field),
            (EvidenceGroup.Address, Direction.Support, _) => (p.AddressDistrict, Address, field),
            (Employment or CompanyAssociation or Relationship, Direction.Support, _) => (p.Association, Association, field),
            (OtherIdentifier, Direction.Support, _) => (p.OtherIdentifier, OtherIdentifierAgreement, field),
            (EntityIdentifier, Direction.Support, _) => (p.EntityIdentifier, ReasonCodes.EntityIdentifierAgreement, field),
            (StatedBirthDate, Direction.Support, >= Strength.Medium) => (p.DobMonth, ReasonCodes.NewsBirthDateAgrees, news),
            (StatedBirthDate, Direction.Support, _) => (p.DobYear, ReasonCodes.NewsBirthDateAgrees, news),
            (StatedAge or StatedBirthDate, Direction.Conflict, _) => (p.StatedDifference, v.Detail!, news),
            (Name, _, _) when NativeNames.In(v) => (p.NativeNameConflict, ReasonCodes.NativeNameConflict, field),
            (StatedAge or StatedBirthDate or StatedGender or TemporalRole, _, _) => (0m, null, news),
            _ => (0m, null, field),
        };
        var reliability = p.Reliability[x.Source];
        return new(EnumCodes.Code(v.Group), x.Code, x.Points * reliability, x.Source, reliability, v.Status, v.Strength, v.Direction, v.Sources);
    }

    public static ConditionScore Condition(SourceCondition c, ScoringPolicy? policy = null)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        if (c.Basis == Cases.Conditions.ConditionBasis.PageReading)
            return SourcePerson(c.LegalStage, !c.ReasonCodes.Contains(SourceConditions.PagePersonNotSuspect), SourceKind.AllowlistedNews, p, c.Type);
        // A firm a page's judgment names: no stage is read, so no stage points; NOT_HIT (a page judged not negative) scores 0.
        if (c.Basis == Cases.Conditions.ConditionBasis.PageJudgment)
            return c.Status == ConditionStatus.NotHit
                ? new(c.Type, [new ScoreItem(EnumCodes.Code(c.Type), ConditionBasis, 0m, SourceKind.AllowlistedNews, p.Reliability[SourceKind.AllowlistedNews])], [], 0m)
                : new(c.Type, [], [ConditionStageUnknown], 0m);
        var (points, code) = c.Status switch
        {
            ConditionStatus.Hit => (p.ConditionBasis, ConditionBasis),
            ConditionStatus.NotHit => (0m, ConditionBasis),
            _ => (p.UnmappedCategory, c.Basis == Cases.Conditions.ConditionBasis.Unmapped ? SourceConditions.UnmappedCategory : AssessmentPolicy.SourceConditionUnknown),
        };
        var reliability = p.Reliability[SourceKind.OfficialList];
        var item = new ScoreItem(EnumCodes.Code(c.Type), code, points * reliability, SourceKind.OfficialList, reliability);
        return new(c.Type, [item], [], item.Points);
    }

    /// <summary>A stage UNKNOWN or no answer is UNKNOWN by rule, outside the sum.</summary>
    public static ConditionScore SourcePerson(LegalStage? stage, bool suspect, SourceKind source, ScoringPolicy? policy = null, ListType type = ListType.AdverseMedia)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        if (stage is not { } s || !p.Stage.TryGetValue(s, out var points))
            return new(type, [], [ConditionStageUnknown], 0);
        var reliability = p.Reliability[source];
        var item = new ScoreItem(EnumCodes.Code(s), ConditionStage, (suspect ? points : 0) * reliability, source, reliability);
        return new(type, [item], [], item.Points);
    }
}
