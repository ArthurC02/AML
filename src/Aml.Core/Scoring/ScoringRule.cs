using System.ComponentModel;
using Aml.Core.Assessment;
using Aml.Core.Identity;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;
using static Aml.Core.Shared.EvidenceGroup;

namespace Aml.Core.Scoring;

/// <summary>Kind of source a scored value comes from; its reliability factor is in <see cref="ScoringPolicy"/>.</summary>
public enum SourceKind { OfficialList, CourtJudgment, PressRelease, AllowlistedNews }

/// <summary>
/// One row of the account: an evidence group of the pair, or a source condition; its points already times the reliability.
/// A group the proposal gives no points (a prerequisite, a missing value, a veto's own group) is a row with 0 points and no code.
/// </summary>
public sealed record ScoreItem(
    [property: Description("項目：身分為證據群組（DATE_OF_BIRTH …），名單條件為名單類型（PEP …），網頁人物為法律階段（INDICTED …）")] string Of,
    [property: Description("此項的代碼，見 /api/codes；提案表不給分的項目（前提條件、缺值、否決本身的群組）為 null")] string? Code,
    [property: Description("分數，已乘來源可信度；不給分為 0")] decimal Points,
    [property: Description("值的來源種類：OFFICIAL_LIST、COURT_JUDGMENT、PRESS_RELEASE、ALLOWLISTED_NEWS")] SourceKind Source,
    [property: Description("來源可信度（提案表），分數已乘上")] decimal Reliability,
    [property: Description("比對狀態；名單條件項為 null")] ComparisonStatus? Status = null,
    [property: Description("支持強度；名單條件項為 null")] Strength? Level = null,
    [property: Description("方向：前提、支持、衝突或中性；名單條件項為 null")] Direction? Direction = null,
    [property: Description("此項所依據的文件（與說明來源 sources 的 id 相同），證據帶有時才有")] IReadOnlyList<string>? Sources = null);

/// <summary>Every evidence group of one pair as a row; by code, what the rules did that the points do not show (the rule
/// that concluded, vetoes, caps and holds); and the sum of the rows.</summary>
public sealed record IdentityScore(
    [property: Description("此組合的每一個證據群組一列，支持、衝突與缺值都列出")] IReadOnlyList<ScoreItem> Items,
    [property: Description("規則所做而分數未顯示的事，各以代碼列出，見 /api/codes：作成結論的規則（直接相符、比對權重）、否決、上限與暫停註記；分數不因此改變")] IReadOnlyList<string> Applied,
    [property: Description("各項分數的總和")] decimal Total);

/// <summary>One source condition of the hit as points.</summary>
public sealed record ConditionScore(
    [property: Description("名單類型")] ListType Type,
    [property: Description("此條件的分數項目")] IReadOnlyList<ScoreItem> Items,
    [property: Description("適用的規則註記，以代碼列出")] IReadOnlyList<string> Applied,
    [property: Description("各項分數的總和")] decimal Total);

/// <summary>
/// The score of one hit as the complete account of its evidence, for the reader (scoring-rule.md#explanation): the rules
/// decide identity and the source condition; the points describe the evidence and conclude nothing.
/// </summary>
public sealed record EvidenceScore(
    [property: Description("說明：分數只說明證據，判定由規則作成")] string Note,
    [property: Description("評分規則版本")] string PolicyVersion,
    [property: Description("評分規則的核准狀態：PROPOSED（提案，未核准）")] string Approval,
    [property: Description("身分的證據分數")] IdentityScore Identity,
    [property: Description("每一個名單條件的分數")] IReadOnlyList<ConditionScore> Conditions);

/// <summary>The PROPOSED points of scoring-rule.md#proposal-table, not approved by the user: they describe the evidence and decide nothing.</summary>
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

/// <summary>
/// The scoring rule (scoring-rule.md) as a deterministic sum of rule items over what the identity pipeline and the source
/// conditions already produced. It decides nothing: the explanation carries it as the account of the evidence, and no
/// deciding code reads it (AnalysisReadsNoScoreTests).
/// </summary>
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

    // The reason codes of the rules that conclude a pair on evidence the points cannot show (identity-adjudication.md).
    private static readonly string[] Concluding =
        [DirectDocumentMatch.Reason, DirectNameBirthMatch.Reason, DirectDocumentBirthMatch.Reason, ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.FsWeightMatch, ReasonCodes.FsWeightNoMatch];

    /// <summary>The note every account carries, in the reviewer's language.</summary>
    public const string Note = "分數完整說明這組比對的證據：每個證據群組一列，支持、衝突與缺值（0 分）都列出，並以代碼列出分數未顯示的規則註記（作成結論的規則、否決、上限與暫停）；"
        + "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。評分權重為提案，未經核准。";

    /// <summary>
    /// The account of one hit: its identity score and one score per source condition, under one policy version.
    /// <paramref name="fromPage"/>: the record is a person read from a received page, so its own fields and its stated values
    /// count at the news factor.
    /// </summary>
    public static EvidenceScore Account(IdentityResult identity, IReadOnlyList<SourceCondition> conditions, bool entityRecord, bool fromPage, ScoringPolicy? policy = null)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        var record = fromPage ? SourceKind.AllowlistedNews : SourceKind.OfficialList;
        return new(Note, p.Version, p.Approval, Identity(identity, entityRecord, p, record), [.. conditions.Select(c => Condition(c, p))]);
    }

    /// <summary>
    /// Identity score of one pair: every evidence group a row (0 points where the proposal gives none), and the vetoes, caps
    /// and holds that apply. A validated hard conflict (the pipeline's NO_MATCH) is listed alone; a pending or downgraded one
    /// is listed with <see cref="HeldPendingValidation"/> and the caps. <paramref name="entityRecord"/>: the Profile is not a Person record.
    /// </summary>
    /// <param name="record">The kind of source the record's own fields come from: a list (1.0), or the page or judgment a
    /// person was read from, whose fields count at that source's factor.</param>
    /// <param name="text">The kind of the text the stated values (age, birth date next to the name) are read from: attached
    /// news by default, a press release or a court text at its own factor, a page at the page's.</param>
    public static IdentityScore Identity(IdentityResult r, bool entityRecord, ScoringPolicy? policy = null,
        SourceKind record = SourceKind.OfficialList, SourceKind text = SourceKind.AllowlistedNews)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        var e = r.Evidence;
        var items = e.Values.OrderBy(v => v.Group).Select(v => Item(v, p, record, text)).ToList();
        var applied = new List<string>();
        if (r.HardConflict is { } hard)
        {
            applied.Add(hard);
            if (r.Decision == IdentityDecision.NoMatch) return new(items, applied, items.Sum(i => i.Points));
            applied.AddRange(r.ReasonCodes.Where(c => c == ReasonCodes.SourceQualityDowngrade));
            applied.Add(HeldPendingValidation);
        }

        // The rule that concluded the pair (a direct match or the match weight): its points alone may look small or large.
        if (r.Decision is IdentityDecision.Match or IdentityDecision.NoMatch) applied.AddRange(r.ReasonCodes.Where(Concluding.Contains));
        bool Is(EvidenceGroup g, ComparisonStatus s) => e.GetValueOrDefault(g)?.Status == s;
        if (entityRecord) applied.Add(CappedEntityRecord);
        if (Is(Document, ComparisonStatus.Conflict)) applied.Add(CappedProfileConflict);
        // A downgraded GENDER_CONFLICT (an agreeing document) is listed with its gender cap, as a stated gender that differs.
        if (Is(EvidenceGroup.Gender, ComparisonStatus.Conflict) || Is(StatedGender, ComparisonStatus.Conflict)) applied.Add(CappedGenderConflict);
        // As stage 3: an agreeing document keeps its row (row 2), the conflict then only listed as its item.
        if (NativeNames.In(e.GetValueOrDefault(Name)) && e.GetValueOrDefault(Document)?.IsSupport != true) applied.Add(CappedNativeNameConflict);
        // A far birth date the Profile notes state (no item, no weight): a review note.
        if (IdentityDecisionPolicy.NotesBirthDiffers(e)) applied.Add(CappedNotesBirthDateConflict);
        // A death before the account was opened (no item, no weight); likewise.
        if (r.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)) applied.Add(CappedDeathBeforeAccountOpening);
        // A Profile DOB fitting the calendar pattern (neutral, no item): uncertain, not agreement.
        if (IdentityDecisionPolicy.CalendarYearPattern(e)) applied.Add(CappedDobCalendarYearPattern);
        return new(items, applied, items.Sum(i => i.Points));
    }

    // Profile fields count at the record's source factor, stated values at their text's. A DOB conflict is a veto (validated
    // hard conflict), outside the sum, so it gives no points. The advisory AGE_IMPLAUSIBLE_AT_DOCUMENT gives none either (0):
    // a weight for it would be a new unapproved weight, and it is a hint for the reviewer, not evidence to sum.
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
            // A pending signal, never validated.
            (Name, _, _) when NativeNames.In(v) => (p.NativeNameConflict, ReasonCodes.NativeNameConflict, field),
            // Stated values come from a text, everything else from the record.
            (StatedAge or StatedBirthDate or StatedGender or TemporalRole, _, _) => (0m, null, news),
            _ => (0m, null, field),
        };
        var reliability = p.Reliability[x.Source];
        return new(EnumCodes.Code(v.Group), x.Code, x.Points * reliability, x.Source, reliability, v.Status, v.Strength, v.Direction, v.Sources);
    }

    /// <summary>
    /// Condition score of a list Profile's condition: the basis as today's determination gives it (HIT 100, UNKNOWN 40,
    /// NOT_HIT 0) times the list's reliability. A person read from a page scores by <see cref="SourcePerson"/>.
    /// </summary>
    public static ConditionScore Condition(SourceCondition c, ScoringPolicy? policy = null)
    {
        var p = policy ?? ScoringPolicy.Proposed;
        if (c.Basis == Screening.ConditionBasis.PageReading)
            return SourcePerson(c.LegalStage, !c.ReasonCodes.Contains(SourceConditions.PagePersonNotSuspect), SourceKind.AllowlistedNews, p, c.Type);
        // A firm a page's judgment names: no stage is read, so no stage points; NOT_HIT (a page judged not negative) scores 0.
        if (c.Basis == Screening.ConditionBasis.PageJudgment)
            return c.Status == ConditionStatus.NotHit
                ? new(c.Type, [new ScoreItem(EnumCodes.Code(c.Type), ConditionBasis, 0m, SourceKind.AllowlistedNews, p.Reliability[SourceKind.AllowlistedNews])], [], 0m)
                : new(c.Type, [], [ConditionStageUnknown], 0m);
        var (points, code) = c.Status switch
        {
            ConditionStatus.Hit => (p.ConditionBasis, ConditionBasis),
            ConditionStatus.NotHit => (0m, ConditionBasis),
            _ => (p.UnmappedCategory, c.Basis == Screening.ConditionBasis.Unmapped ? SourceConditions.UnmappedCategory : AssessmentPolicy.SourceConditionUnknown),
        };
        var reliability = p.Reliability[SourceKind.OfficialList];
        var item = new ScoreItem(EnumCodes.Code(c.Type), code, points * reliability, SourceKind.OfficialList, reliability);
        return new(c.Type, [item], [], item.Points);
    }

    /// <summary>
    /// Condition score of a person read from a page or judgment: the stage the vote gives, times the source's reliability;
    /// not a suspect scores 0. A stage UNKNOWN (or no answer, null) is UNKNOWN by rule, outside the sum.
    /// </summary>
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
