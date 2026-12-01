using Aml.Core.Ports;
using Aml.Core.Screening.Stage;
using Aml.Core.Subjects;

namespace Aml.Core.Screening;

/// <summary>List-type determination and source conditions (docs/decisions.md#sources-and-list-types).</summary>
public static class SourceConditions
{
    public const string PolicyVersion = "source-policy-0.3";
    public const string SanctionMeasureNotConfirmed = "SANCTION_MEASURE_NOT_CONFIRMED";
    public const string UnmappedCategory = "UNMAPPED_CATEGORY";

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
    /// <param name="asOf">The analysis date, for whether a PEP's roles have all ended; today (UTC) when not given.</param>
    /// <param name="stageReaders">The configured stage models, which vote with the rules on the stage in attached news
    /// (<see cref="StageVote"/>); none: the rules alone.</param>
    public static IReadOnlyList<SourceCondition> Determine(SourceProfile profile, bool isRca, string? news, ListFlags? flags = null, DateOnly? asOf = null,
        IReadOnlyList<IStageReader>? stageReaders = null) =>
        DetermineWithNews(profile, isRca, news is null ? [] : [news], flags, asOf, stageReaders);

    /// <summary>As <see cref="Determine"/>, with every news item attached to the Profile (<see cref="NewsStage"/>).</summary>
    public static IReadOnlyList<SourceCondition> DetermineWithNews(SourceProfile profile, bool isRca, IReadOnlyList<string> news, ListFlags? flags = null,
        DateOnly? asOf = null, IReadOnlyList<IStageReader>? stageReaders = null)
    {
        var today = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        flags ??= ListFlags.None;
        var mapped = profile.Categories.Select(ListCategories.MapCategory).Distinct().ToList();
        var decided = new List<Decision>();
        if (!flags.AllMissing) DecideFromFlags(decided, profile, mapped, flags);
        DecideFromUnflaggedCategories(decided, mapped, flags);
        DecideRca(decided, mapped, flags, isRca);
        var conflict = !flags.AllMissing && FlagsContradictCategories(decided, mapped);
        var risks = ListCategories.AdverseMediaRiskCategories(profile);
        return decided.Select(d => Condition(d, profile, risks, news, conflict, today, stageReaders ?? [])).ToList();
    }

    // 黑名單 = NO never clears a Sanction category: that condition is UNKNOWN for review.
    private static void DecideFromFlags(List<Decision> decided, SourceProfile profile, List<ListType> mapped, ListFlags flags)
    {
        var blacklist = BlacklistType(profile, mapped);
        FromFlag(decided, ListType.Pep, flags.Pep, null);
        if (mapped.Contains(ListType.Sanction) && flags.Blacklist == FlagValue.No)
            decided.Add(new(ListType.Sanction, ConditionStatus.Unknown, ConditionBasis.Flag, FlagCategoryConflict));
        else
            FromFlag(decided, blacklist, flags.Blacklist, blacklist == ListType.Unknown ? BlacklistTypeUndecided : null);
        FromFlag(decided, ListType.AdverseMedia, flags.AdverseNews, null);
    }

    private static void DecideFromUnflaggedCategories(List<Decision> decided, List<ListType> mapped, ListFlags flags)
    {
        foreach (var t in mapped.Where(t => FlagFor(t, flags) == FlagValue.Missing && !decided.Any(d => d.Type == t)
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

    private static SourceCondition Condition(Decision d, SourceProfile profile, IReadOnlyList<string> risks, IReadOnlyList<string> news, bool conflict, DateOnly today,
        IReadOnlyList<IStageReader> stageReaders)
    {
        var c = Shape(d.Type, profile, risks, news, today, stageReaders);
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

    private static SourceCondition Shape(ListType t, SourceProfile profile, IReadOnlyList<string> risks, IReadOnlyList<string> news, DateOnly today,
        IReadOnlyList<IStageReader> stageReaders) => t switch
        {
            ListType.AdverseMedia => AdverseMedia(profile, risks, news, stageReaders),
            ListType.OtherOfficialList when IsActiveWantedList(profile.OfficialList) =>
                Hit(ListType.OfficialWantedList) with { LegalStage = LegalStage.Wanted, LegalStageBasis = StageBasis.OfficialWantedList },
            ListType.Sanction => Sanction(profile),
            ListType.Pep or ListType.Rca => Hit(t) with
            {
                PepType = PepScope.PepType(profile, t, today),
                ReasonCodes = PepScope.OutsideStatutoryScope(profile) ? [RcaOutsideStatutoryScope] : [],
            },
            ListType.Unknown => new SourceCondition(t, ConditionStatus.Unknown, ConditionBasis.Unmapped, [], LegalStage.Unknown, null, PolicyVersion, []),
            _ => Hit(t),
        };

    private static SourceCondition AdverseMedia(SourceProfile profile, IReadOnlyList<string> risks, IReadOnlyList<string> news, IReadOnlyList<IStageReader> stageReaders)
    {
        var c = Hit(ListType.AdverseMedia) with
        {
            RiskCategories = risks,
            AmlRelevance = PredicateOffences.Relevance(risks, news.Count == 0 ? null : string.Join("\n\n", news), profile),
        };
        if (news.Count == 0) return c;
        var ((stage, basis), codes, readers) = NewsStage(news, profile.Names, stageReaders);
        return c with { LegalStage = stage, LegalStageBasis = basis, StageReaders = readers, ReasonCodes = codes };
    }

    public const string NewsItemsDiffer = "STAGE_NEWS_ITEMS_DIFFER";

    /// <summary>
    /// The stage of the Profile person in its attached news: each item is read as one text is (the rules, voted with the
    /// configured models, <see cref="StageVote"/>), then the items are set side by side. An item that reads no stage says
    /// nothing; when every item that reads one reads the same, that stage stands (with the basis of the last such item);
    /// when they differ, UNKNOWN with STAGE_NEWS_ITEMS_DIFFER, for a reviewer to read. A missing model answer in any item
    /// is UNKNOWN with STAGE_READER_NO_ANSWER whatever the others read, never their stage. One item: that item's vote, readers without an item number.
    /// </summary>
    private static (StageReading Reading, IReadOnlyList<string> Codes, IReadOnlyList<StageReaderResult>? Readers) NewsStage(
        IReadOnlyList<string> news, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders)
    {
        var several = news.Count > 1;
        var items = news.Select((text, i) =>
        {
            var rules = LegalStageReading.FromNews(text, names);
            if (stageReaders.Count == 0) return new ItemStage(rules, false, false, []);
            var (reading, disagree, noAnswer, readers) = StageVote.Read(rules, text, names, stageReaders);
            return new ItemStage(reading, disagree, noAnswer, several ? [.. readers.Select(r => r with { Item = i + 1 })] : readers);
        }).ToList();
        var noAnswerAnywhere = items.Exists(x => x.NoAnswer);
        var known = items.Where(x => x.Reading.Stage != LegalStage.Unknown).ToList();
        var differ = known.Select(x => x.Reading.Stage).Distinct().Count() > 1;
        var reading = noAnswerAnywhere || differ ? new StageReading(LegalStage.Unknown, null)
            : known.Count > 0 ? known[^1].Reading
            : items[^1].Reading;
        var codes = new[]
        {
            items.Exists(x => x.Disagree) ? StageVote.ReadersDisagree : null,
            noAnswerAnywhere ? StageVote.ReaderNoAnswer : null,
            differ ? NewsItemsDiffer : null,
        }.OfType<string>().ToList();
        return (reading, codes, stageReaders.Count == 0 ? null : [.. items.SelectMany(x => x.Readers)]);
    }

    private sealed record ItemStage(StageReading Reading, bool Disagree, bool NoAnswer, IReadOnlyList<StageReaderResult> Readers);

    public const string PagePersonNotSuspect = "PAGE_PERSON_NOT_SUSPECT";
    public const string PageStageNotRead = "PAGE_STAGE_NOT_READ";

    /// <summary>
    /// The condition of a person read from a received page (external-sources.md#common-path): ADVERSE_MEDIA with the legal
    /// stage the page reading already gave that person (the rules, voted with the stage models when they were configured),
    /// never read again here. A victim's or an official's role word the rules read next to the name (被害人, 告訴人, 檢察官 …) is
    /// NOT_HIT; 證人 is not, since a co-defendant testifying is written 證人 (measured). The news models' party is not used (a
    /// model's role is not measured). Otherwise a stage gives HIT and no stage UNKNOWN.
    /// </summary>
    public static IReadOnlyList<SourceCondition> FromPage(Pages.PagePerson person, SourceProfile profile, string text)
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
            new(ListType.AdverseMedia, status, ConditionBasis.PageReading, [], person.Stage, PredicateOffences.Relevance([], text, profile), PolicyVersion, codes,
                LegalStageBasis: person.StageBasis, StageReaders: person.StageReaders),
        ];
    }

    private static ListType BlacklistType(SourceProfile p, IReadOnlyList<ListType> mapped) =>
        p.OfficialList?.List.Contains("Sanction", StringComparison.OrdinalIgnoreCase) == true || mapped.Contains(ListType.Sanction) ? ListType.Sanction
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

    private static bool IsActive(OfficialListEntry e) => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase);

    private static bool IsActiveWantedList(OfficialListEntry? e) =>
        e is not null && IsActive(e)
        && (e.List.Contains("Wanted", StringComparison.OrdinalIgnoreCase) || e.List.Contains("通緝", StringComparison.Ordinal));
}
