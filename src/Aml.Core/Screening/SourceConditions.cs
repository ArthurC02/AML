using Aml.Core.Normalization;
using Aml.Core.Screening.Stage;
using Aml.Core.Subjects;

namespace Aml.Core.Screening;

/// <summary>List-type determination and source conditions (docs/decisions.md#sources-and-list-types).</summary>
public static class SourceConditions
{
    public const string PolicyVersion = "source-policy-0.3";
    public const string SanctionMeasureNotConfirmed = "SANCTION_MEASURE_NOT_CONFIRMED";
    public const string UnmappedCategory = "UNMAPPED_CATEGORY";
    public const string OfficialListEntryNotActive = "OFFICIAL_LIST_ENTRY_NOT_ACTIVE";

    public const string FlagUnparseable = "FLAG_UNPARSEABLE";
    public const string FlagCategoryConflict = "FLAG_CATEGORY_CONFLICT";
    public const string BlacklistTypeUndecided = "BLACKLIST_TYPE_UNDECIDED";
    public const string FlagIsRca = "IS_RCA_FLAG";
    public const string RcaOutsideStatutoryScope = "RCA_OUTSIDE_STATUTORY_SCOPE";
    public const string PepFamily = "PEP_FAMILY";
    public const string PepCloseAssociate = "PEP_CLOSE_ASSOCIATE";
    public const string RcaUnconfirmed = "RCA_UNCONFIRMED";
    public const string FormerPep = "FORMER_PEP";

    private readonly record struct Decision(ListType Type, ConditionStatus Status, ConditionBasis Basis, string? Code);

    /// <summary>
    /// A flag with a value (NO counts) decides its own list types and wins over a contradicting category, recording the
    /// conflict; a mapped category whose flag is MISSING keeps its category condition.
    /// </summary>
    /// <param name="asOf">The analysis date, for whether a PEP's roles have all ended. A Case always passes the bank's analysis
    /// date (CaseService, Analysis:TimeZone); the fallback to today's UTC date when not given is for the tools only.</param>
    /// <param name="stageReaders">The configured stage models, which vote with the rules on the stage in attached news
    /// (<see cref="StageVote"/>); none: the rules alone.</param>
    public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, ListFlags? flags = null, DateOnly? asOf = null,
        IReadOnlyList<IStageReader>? stageReaders = null) =>
        DetermineWithNews(profile, isRca, news is null ? [] : [news], flags, asOf, stageReaders);

    /// <summary>
    /// As <see cref="Determine"/>, with every news item attached to the Profile: the items are read into their stage reading
    /// (<see cref="NewsStageReading.Read"/>) only when an ADVERSE_MEDIA condition takes it, so the models are asked only then.
    /// </summary>
    public static IReadOnlyList<SourceCondition> DetermineWithNews(SourceProfile profile, bool isRca, IReadOnlyList<string> news, ListFlags? flags = null,
        DateOnly? asOf = null, IReadOnlyList<IStageReader>? stageReaders = null)
    {
        flags ??= ListFlags.None;
        var (decided, conflict) = Decide(profile, isRca, flags);
        var reading = TakesReading(decided) ? NewsStageReading.Read(news, profile.Names, stageReaders ?? []) : null;
        return Conditions(decided, conflict, profile, reading, asOf);
    }

    /// <summary>Whether the Profile's attached news is read into its stage reading: only for an ADVERSE_MEDIA condition,
    /// decided from the flags and categories before any news is read.</summary>
    public static bool TakesNewsReading(SourceProfile profile, bool isRca, ListFlags? flags = null) =>
        TakesReading(Decide(profile, isRca, flags ?? ListFlags.None).Decided);

    private static bool TakesReading(List<Decision> decided) => decided.Any(d => d.Type == ListType.AdverseMedia);

    /// <summary>
    /// As <see cref="DetermineWithNews"/>, from the stage reading of the Profile's attached news made elsewhere (null: no
    /// news): no text is read and no model asked here. That it was read for the Profile's names is trusted, not checked.
    /// </summary>
    public static IReadOnlyList<SourceCondition> DetermineFromReading(SourceProfile profile, bool isRca, NewsStageReading? reading, ListFlags? flags = null,
        DateOnly? asOf = null)
    {
        var (decided, conflict) = Decide(profile, isRca, flags ?? ListFlags.None);
        return Conditions(decided, conflict, profile, reading, asOf);
    }

    private static (List<Decision> Decided, bool Conflict) Decide(SourceProfile profile, bool isRca, ListFlags flags)
    {
        var mapped = profile.Categories.Select(ListCategories.MapCategory).Distinct().ToList();
        var decided = new List<Decision>();
        if (!flags.AllMissing) DecideFromFlags(decided, profile, mapped, flags);
        DecideFromUnflaggedCategories(decided, mapped, flags);
        DecideRca(decided, mapped, flags, isRca);
        return (decided, !flags.AllMissing && FlagsContradictCategories(decided, mapped));
    }

    private static List<SourceCondition> Conditions(List<Decision> decided, bool conflict, SourceProfile profile, NewsStageReading? reading, DateOnly? asOf)
    {
        var today = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var risks = ListCategories.AdverseMediaRiskCategories(profile);
        return [.. decided.Select(d => Condition(d, profile, risks, reading, conflict, today))];
    }

    // 黑名單 = NO never clears a Sanction category, nor an entry naming a sanction unless its status says it is no longer in
    // force: that condition is UNKNOWN for review.
    private static void DecideFromFlags(List<Decision> decided, SourceProfile profile, List<ListType> mapped, ListFlags flags)
    {
        var blacklist = BlacklistType(profile, mapped);
        FromFlag(decided, ListType.Pep, flags.Pep, null);
        var sanctionEntryInForce = profile.OfficialList is { } e && NamesSanction(e) && !NoLongerInForce(e);
        if ((mapped.Contains(ListType.Sanction) || sanctionEntryInForce) && flags.Blacklist == FlagValue.No)
            decided.Add(new(ListType.Sanction, ConditionStatus.Unknown, ConditionBasis.Flag, FlagCategoryConflict));
        else
            FromFlag(decided, blacklist, flags.Blacklist, blacklist == ListType.Unknown ? BlacklistTypeUndecided : null);
        FromFlag(decided, ListType.AdverseMedia, flags.AdverseNews, null);
    }

    // No flag speaks for an unmapped category: it keeps its own UNKNOWN condition beside a 黑名單 decision of undecided type.
    private static void DecideFromUnflaggedCategories(List<Decision> decided, List<ListType> mapped, ListFlags flags)
    {
        foreach (var t in mapped.Where(t => FlagFor(t, flags) == FlagValue.Missing && (t == ListType.Unknown || !decided.Any(d => d.Type == t))
                     && !(t == ListType.Rca && flags.Rca == FlagValue.No)))
            decided.Add(t == ListType.Unknown
                ? new(t, ConditionStatus.Unknown, ConditionBasis.Unmapped, UnmappedCategory)
                : new(t, ConditionStatus.Hit, ConditionBasis.CategoryMapping, null));
    }

    // Is RCA? = NO never clears an RCA category: that condition is UNKNOWN for review. Is RCA? = YES always adds RCA.
    private static void DecideRca(List<Decision> decided, List<ListType> mapped, ListFlags flags, bool isRca)
    {
        if (mapped.Contains(ListType.Rca) && flags.Rca == FlagValue.No)
            decided.Add(new(ListType.Rca, ConditionStatus.Unknown, ConditionBasis.Flag, FlagCategoryConflict));
        if (isRca && !decided.Any(d => d.Type == ListType.Rca)) decided.Add(new(ListType.Rca, ConditionStatus.Hit, ConditionBasis.Flag, FlagIsRca));
    }

    private static bool FlagsContradictCategories(List<Decision> decided, List<ListType> mapped) =>
        mapped.Any(t => t is not ListType.Unknown && !decided.Any(d => d.Status == ConditionStatus.Hit && d.Type == t));

    private static SourceCondition Condition(Decision d, SourceProfile profile, IReadOnlyList<string> risks, NewsStageReading? reading, bool conflict, DateOnly today)
    {
        var c = Shape(d.Type, profile, risks, reading, today);
        if (d.Status != ConditionStatus.Hit) c = c with { Status = d.Status };
        var codes = c.ReasonCodes.Concat(new[] { d.Code, conflict ? FlagCategoryConflict : null }.OfType<string>()).Distinct().ToList();
        return c with { Basis = d.Basis, ReasonCodes = codes };
    }

    private static void FromFlag(List<Decision> decided, ListType t, FlagValue v, string? codeWhenYes)
    {
        if (v == FlagValue.Missing) return;
        var status = v switch
        {
            FlagValue.Yes => ConditionStatus.Hit,
            FlagValue.No => ConditionStatus.NotHit,
            _ => ConditionStatus.Unknown,
        };
        decided.Add(new(t, status, ConditionBasis.Flag, v == FlagValue.Unparseable ? FlagUnparseable : v == FlagValue.Yes ? codeWhenYes : null));
    }

    private static FlagValue FlagFor(ListType t, ListFlags f) => t switch
    {
        ListType.Pep => f.Pep,
        ListType.AdverseMedia => f.AdverseNews,
        ListType.Sanction or ListType.OtherOfficialList => f.Blacklist,
        _ => FlagValue.Missing,
    };

    private static SourceCondition Shape(ListType t, SourceProfile profile, IReadOnlyList<string> risks, NewsStageReading? reading, DateOnly today) => t switch
    {
        ListType.AdverseMedia => AdverseMedia(profile, risks, reading),
        ListType.OtherOfficialList when IsActiveWantedList(profile.OfficialList) =>
            Hit(ListType.OfficialWantedList) with { LegalStage = LegalStage.Wanted, LegalStageBasis = StageBasis.OfficialWantedList },
        ListType.Sanction => Sanction(profile),
        ListType.OtherOfficialList when profile.OfficialList is { } e && !string.IsNullOrWhiteSpace(e.Status) && !IsActive(e) =>
            Hit(t) with { Status = ConditionStatus.Unknown, ReasonCodes = [OfficialListEntryNotActive] },
        ListType.Pep or ListType.Rca => Hit(t) with
        {
            PepType = PepScope.PepType(profile, t, today),
            ReasonCodes = PepScope.OutsideStatutoryScope(profile) ? [RcaOutsideStatutoryScope] : [],
        },
        ListType.Unknown => new SourceCondition(t, ConditionStatus.Unknown, ConditionBasis.Unmapped, [], LegalStage.Unknown, null, PolicyVersion, []),
        _ => Hit(t),
    };

    private static SourceCondition AdverseMedia(SourceProfile profile, IReadOnlyList<string> risks, NewsStageReading? reading)
    {
        var c = Hit(ListType.AdverseMedia) with { RiskCategories = risks, AmlRelevance = PredicateOffences.Relevance(risks, reading?.Relevance, profile) };
        return reading is null ? c
            : c with { LegalStage = reading.Stage, LegalStageBasis = reading.Basis, StageReaders = reading.StageReaders, ReasonCodes = reading.ReasonCodes };
    }

    public const string PagePersonNotSuspect = "PAGE_PERSON_NOT_SUSPECT";
    public const string PageStageNotRead = "PAGE_STAGE_NOT_READ";

    /// <summary>
    /// The condition of a person read from a received page (external-sources.md#common-path): ADVERSE_MEDIA with the legal
    /// stage the page reading already gave that person (the rules, voted with the stage models when they were configured),
    /// never read again here. A victim's or an official's role word the rules read next to the name (被害人, 告訴人, 檢察官 …) is
    /// NOT_HIT; 證人 is not, since a co-defendant testifying is written 證人 (measured). The news models' party is not used (a
    /// model's role is not measured). Otherwise a stage gives HIT and no stage UNKNOWN. The AML relevance is weighed from the
    /// page text's relevance facts (<paramref name="stated"/>), read where the text is at hand.
    /// </summary>
    public static IReadOnlyList<SourceCondition> FromPage(Pages.PagePerson person, SourceProfile profile, AmlRelevanceStated stated)
    {
        var rulesReadNonSuspect = person.ReadBy == Pages.PersonReadBy.RuleRead
            && person.Party is PublicText.NewsParty.Victim or PublicText.NewsParty.Official;
        var status = rulesReadNonSuspect ? ConditionStatus.NotHit : person.Stage == LegalStage.Unknown ? ConditionStatus.Unknown : ConditionStatus.Hit;
        var codes = person.StageReasonCodes.Append(status switch
        {
            ConditionStatus.NotHit => PagePersonNotSuspect,
            ConditionStatus.Unknown when person.StageReasonCodes.Count == 0 => PageStageNotRead,
            _ => null,
        }).OfType<string>().ToList();
        return
        [
            new(ListType.AdverseMedia, status, ConditionBasis.PageReading, [], person.Stage, PredicateOffences.Relevance([], stated, profile), PolicyVersion, codes,
                LegalStageBasis: person.StageBasis, StageReaders: person.StageReaders),
        ];
    }

    public const string PageJudgedNotNegative = "PAGE_JUDGED_NOT_NEGATIVE";
    public const string PageFirmStageNotRead = "PAGE_FIRM_STAGE_NOT_READ";

    /// <summary>
    /// The condition of a firm a received page's judgment names (external-sources.md#a-firm-named-on-a-received-page):
    /// ADVERSE_MEDIA by a fixed rule from the page's judgment, the legal stage not read for a firm. A page judged NOT_NEGATIVE
    /// is NOT_HIT (a guard: such a page has no parties); any other tier UNKNOWN, since which step the firm is at is not read
    /// and a party the model names proposes a candidate, it does not show the event is this firm's. Never HIT.
    /// </summary>
    public static IReadOnlyList<SourceCondition> FromPageJudgment(Pages.PageJudgment judgment)
    {
        var notNegative = judgment.Tier == Pages.PageTier.NotNegative;
        return
        [
            new(ListType.AdverseMedia, notNegative ? ConditionStatus.NotHit : ConditionStatus.Unknown, ConditionBasis.PageJudgment, [], LegalStage.Unknown, null,
                PolicyVersion, [notNegative ? PageJudgedNotNegative : PageFirmStageNotRead]),
        ];
    }

    private static ListType BlacklistType(SourceProfile p, IReadOnlyList<ListType> mapped) =>
        p.OfficialList is { } e && NamesSanction(e) || mapped.Contains(ListType.Sanction) ? ListType.Sanction
        : mapped.Contains(ListType.OtherOfficialList) || p.OfficialList is not null ? ListType.OtherOfficialList
        : ListType.Unknown;

    private static SourceCondition Hit(ListType t) =>
        new(t, ConditionStatus.Hit, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, PolicyVersion, []);

    /// <summary>A generic Active Profile is not an active sanction measure: HIT needs an active, named measure.</summary>
    private static SourceCondition Sanction(SourceProfile p) =>
        p.OfficialList is { } e && ConfirmsSanctionMeasure(e)
            ? Hit(ListType.Sanction) with { Program = e.List, Jurisdiction = e.Authority }
            : Hit(ListType.Sanction) with { Status = ConditionStatus.Unknown, ReasonCodes = [SanctionMeasureNotConfirmed] };

    private static bool ConfirmsSanctionMeasure(OfficialListEntry e) => IsActive(e) && !IsActiveWantedList(e);

    // OFAC's Specially Designated Nationals list, and 制裁 as Taiwan's own lists write it.
    private static bool NamesSanction(OfficialListEntry e) =>
        e.List.Contains("Sanction", StringComparison.OrdinalIgnoreCase) || e.List.Contains("Specially Designated", StringComparison.OrdinalIgnoreCase)
        || e.List.Contains("制裁", StringComparison.Ordinal);

    private static bool IsActive(OfficialListEntry e) => e.Status.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase);

    // The statuses that positively say an entry is no longer in force; any other, blank included, may still be.
    private static readonly string[] NotInForceStatuses = ["Delisted", "Inactive", "Removed", "Expired", "Revoked", "已除名", "解除"];

    private static bool NoLongerInForce(OfficialListEntry e) => NotInForceStatuses.Contains(e.Status.Trim(), StringComparer.OrdinalIgnoreCase);

    private static bool IsActiveWantedList(OfficialListEntry? e) =>
        e is not null && IsActive(e)
        && (e.List.Contains("Wanted", StringComparison.OrdinalIgnoreCase) || e.List.Contains("通緝", StringComparison.Ordinal));
}
