using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.Cases.Conditions;

public static class SourceConditions
{
    public const string PolicyVersion = "source-policy-0.5";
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

    private static readonly Decision Unmapped = new(ListType.Unknown, ConditionStatus.Unknown, ConditionBasis.Unmapped, UnmappedCategory);

    public static bool TakesNewsReading(ListedProfile listed) => Decide(listed).Decided.Any(d => d.Type == ListType.AdverseMedia);

    public static IReadOnlyList<SourceCondition> Determine(ListedProfile listed, NewsStageReading? reading, DateOnly asOf) =>
        Conditions(WithMostSevereEntry(listed, asOf), reading, asOf);

    private static ListedProfile WithMostSevereEntry(ListedProfile listed, DateOnly asOf) =>
        listed.Profile is { OfficialList: { } first, FurtherOfficialLists: { } further }
            ? further.Prepend(first).Select(e => listed with { Profile = listed.Profile with { OfficialList = e } }).MinBy(l => ListSeverity(l, asOf))!
            : listed;

    private static (int Status, ListType Type) ListSeverity(ListedProfile listed, DateOnly asOf) =>
        Conditions(listed, null, asOf)
            .Where(c => c.Type is ListType.Sanction or ListType.OfficialWantedList or ListType.OtherOfficialList)
            .Select(c => (c.Status switch { ConditionStatus.Hit => 0, ConditionStatus.Unknown => 1, _ => 2 }, c.Type))
            .DefaultIfEmpty().Min();

    private static (List<Decision> Decided, bool Conflict) Decide(ListedProfile listed)
    {
        var flags = listed.Flags;
        var mapped = listed.Profile.Categories.Select(ListCategories.MapCategory).Distinct().ToList();
        var decided = flags.AllMissing ? [] : DecidedByFlags(listed.Profile, mapped, flags);
        DecideFromUnflaggedCategories(decided, mapped, flags);
        DecideRca(decided, mapped, listed);
        if (decided.Count == 0) decided.Add(Unmapped);
        return (decided, !flags.AllMissing && FlagsContradictCategories(decided, mapped));
    }

    private static List<SourceCondition> Conditions(ListedProfile listed, NewsStageReading? reading, DateOnly asOf)
    {
        var (decided, conflict) = Decide(listed);
        return [.. decided.Select(d => AsDecided(d.Type == ListType.AdverseMedia ? AdverseMedia(listed.Profile, reading) : Shape(d.Type, listed.Profile, asOf), d, conflict))];
    }

    private static List<Decision> DecidedByFlags(SourceProfile profile, List<ListType> mapped, ListFlags flags)
    {
        Decision?[] decided =
            [FromFlag(ListType.Pep, flags.Pep, null), FromBlacklistFlag(profile, mapped, flags.Blacklist), FromFlag(ListType.AdverseMedia, flags.AdverseNews, null)];
        return [.. decided.OfType<Decision>()];
    }

    private static Decision? FromBlacklistFlag(SourceProfile profile, List<ListType> mapped, FlagValue blacklist)
    {
        var sanctionEntryInForce = profile.OfficialList is { } e && NamesSanction(e) && !NoLongerInForce(e);
        var sanctionDenied = (mapped.Contains(ListType.Sanction) || sanctionEntryInForce) && blacklist == FlagValue.No;
        if (sanctionDenied) return new(ListType.Sanction, ConditionStatus.Unknown, ConditionBasis.Flag, FlagCategoryConflict);
        var type = BlacklistType(profile, mapped);
        return FromFlag(type, blacklist, type == ListType.Unknown ? BlacklistTypeUndecided : null);
    }

    private static void DecideFromUnflaggedCategories(List<Decision> decided, List<ListType> mapped, ListFlags flags)
    {
        foreach (var t in mapped.Where(t => FlagFor(t, flags) == FlagValue.Missing && (t == ListType.Unknown || !decided.Any(d => d.Type == t))
                     && !(t == ListType.Rca && flags.Rca == FlagValue.No)))
            decided.Add(t == ListType.Unknown
                ? Unmapped
                : new(t, ConditionStatus.Hit, ConditionBasis.CategoryMapping, null));
    }

    private static void DecideRca(List<Decision> decided, List<ListType> mapped, ListedProfile listed)
    {
        if (mapped.Contains(ListType.Rca) && listed.Flags.Rca == FlagValue.No)
            decided.Add(new(ListType.Rca, ConditionStatus.Unknown, ConditionBasis.Flag, FlagCategoryConflict));
        if (listed.IsRca && !decided.Any(d => d.Type == ListType.Rca)) decided.Add(new(ListType.Rca, ConditionStatus.Hit, ConditionBasis.Flag, FlagIsRca));
    }

    private static bool FlagsContradictCategories(List<Decision> decided, List<ListType> mapped) =>
        mapped.Any(t => t is not ListType.Unknown && !decided.Any(d => d.Status == ConditionStatus.Hit && d.Type == t));

    private static SourceCondition AsDecided(SourceCondition c, Decision d, bool conflict)
    {
        if (d.Status != ConditionStatus.Hit) c = c with { Status = d.Status };
        var codes = c.ReasonCodes.Concat(new[] { d.Code, conflict ? FlagCategoryConflict : null }.OfType<string>()).Distinct().ToList();
        return c with { Basis = d.Basis, ReasonCodes = codes };
    }

    private static Decision? FromFlag(ListType t, FlagValue v, string? codeWhenYes) => v switch
    {
        FlagValue.Missing => null,
        FlagValue.Yes => new(t, ConditionStatus.Hit, ConditionBasis.Flag, codeWhenYes),
        FlagValue.No => new(t, ConditionStatus.NotHit, ConditionBasis.Flag, null),
        _ => new(t, ConditionStatus.Unknown, ConditionBasis.Flag, FlagUnparseable),
    };

    private static FlagValue FlagFor(ListType t, ListFlags f) => t switch
    {
        ListType.Pep => f.Pep,
        ListType.AdverseMedia => f.AdverseNews,
        ListType.Sanction or ListType.OtherOfficialList => f.Blacklist,
        _ => FlagValue.Missing,
    };

    private static SourceCondition Shape(ListType t, SourceProfile profile, DateOnly today) => t switch
    {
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

    private static SourceCondition AdverseMedia(SourceProfile profile, NewsStageReading? reading)
    {
        var risks = ListCategories.AdverseMediaRiskCategories(profile);
        var c = Hit(ListType.AdverseMedia) with { RiskCategories = risks, AmlRelevance = PredicateOffences.Relevance(risks, reading?.Relevance, profile) };
        return reading is null ? c
            : c with { LegalStage = reading.Stage, LegalStageBasis = reading.Basis, StageReaders = reading.StageReaders, ReasonCodes = reading.ReasonCodes };
    }

    public const string DocumentPersonNotSuspect = "DOCUMENT_PERSON_NOT_SUSPECT";
    public const string DocumentStageNotRead = "DOCUMENT_STAGE_NOT_READ";

    public const string DocumentRoleAgainstConviction = "DOCUMENT_ROLE_AGAINST_CONVICTION";

    public static IReadOnlyList<SourceCondition> FromDocument(PublicTextReading.Documents.DocumentPerson person, SourceProfile profile, AmlRelevanceStated stated)
    {
        var rulesReadNonSuspect = person.ReadBy == PublicTextReading.Documents.PersonReadBy.RuleRead
            && person.Party is PublicTextReading.NamedPersons.NewsParty.Victim or PublicTextReading.NamedPersons.NewsParty.Official;
        (ConditionStatus Status, string? Code) read = (rulesReadNonSuspect, person.Stage) switch
        {
            (true, LegalStage.Convicted) => (ConditionStatus.Unknown, DocumentRoleAgainstConviction),
            (true, _) => (ConditionStatus.NotHit, DocumentPersonNotSuspect),
            (false, LegalStage.Unknown) => (ConditionStatus.Unknown, person.StageReasonCodes.Count == 0 ? DocumentStageNotRead : null),
            (false, _) => (ConditionStatus.Hit, null),
        };
        IReadOnlyList<string> codes = read.Code is { } code ? [.. person.StageReasonCodes, code] : person.StageReasonCodes;
        return
        [
            new(ListType.AdverseMedia, read.Status, ConditionBasis.DocumentReading, [], person.Stage, PredicateOffences.Relevance([], stated, profile), PolicyVersion, codes,
                LegalStageBasis: person.StageBasis, StageReaders: person.StageReaders),
        ];
    }

    public const string PageJudgedNotNegative = "PAGE_JUDGED_NOT_NEGATIVE";
    public const string DocumentFirmStageNotRead = "DOCUMENT_FIRM_STAGE_NOT_READ";

    public static IReadOnlyList<SourceCondition> FromPageJudgment(PublicTextReading.Documents.PageJudgment judgment)
    {
        var notNegative = judgment.Tier == PublicTextReading.Documents.PageTier.NotNegative;
        return
        [
            new(ListType.AdverseMedia, notNegative ? ConditionStatus.NotHit : ConditionStatus.Unknown, ConditionBasis.PageJudgment, [], LegalStage.Unknown, null,
                PolicyVersion, [notNegative ? PageJudgedNotNegative : DocumentFirmStageNotRead]),
        ];
    }

    private static ListType BlacklistType(SourceProfile p, IReadOnlyList<ListType> mapped)
    {
        if (p.OfficialList is { } e && NamesSanction(e) || mapped.Contains(ListType.Sanction)) return ListType.Sanction;
        return mapped.Contains(ListType.OtherOfficialList) || p.OfficialList is not null ? ListType.OtherOfficialList : ListType.Unknown;
    }

    private static SourceCondition Hit(ListType t) =>
        new(t, ConditionStatus.Hit, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, PolicyVersion, []);

    private static SourceCondition Sanction(SourceProfile p) =>
        p.OfficialList is { } e && ConfirmsSanctionMeasure(e)
            ? Hit(ListType.Sanction) with { Program = e.List, Jurisdiction = e.Authority }
            : Hit(ListType.Sanction) with { Status = ConditionStatus.Unknown, ReasonCodes = [SanctionMeasureNotConfirmed] };

    private static bool ConfirmsSanctionMeasure(OfficialListEntry e) => IsActive(e) && !IsActiveWantedList(e);

    private static bool NamesSanction(OfficialListEntry e) =>
        e.List.Contains(OfficialListWords.Sanction, StringComparison.OrdinalIgnoreCase) || e.List.Contains(OfficialListWords.SpeciallyDesignated, StringComparison.OrdinalIgnoreCase)
        || e.List.Contains(OfficialListWords.SanctionInTaiwan, StringComparison.Ordinal);

    private static bool IsActive(OfficialListEntry e) => e.Status.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] NotInForceStatuses = ["Delisted", "Inactive", "Removed", "Expired", "Revoked", "已除名", "解除"];

    private static bool NoLongerInForce(OfficialListEntry e) => NotInForceStatuses.Contains(e.Status.Trim(), StringComparer.OrdinalIgnoreCase);

    private static bool IsActiveWantedList(OfficialListEntry? e) =>
        e is not null && IsActive(e)
        && (e.List.Contains(OfficialListWords.Wanted, StringComparison.OrdinalIgnoreCase) || e.List.Contains(OfficialListWords.WantedInTaiwan, StringComparison.Ordinal));
}
