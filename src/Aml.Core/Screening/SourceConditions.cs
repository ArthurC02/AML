using System.ComponentModel;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Ports;
using Aml.Core.Screening.Stage;
using Aml.Core.Subjects;

namespace Aml.Core.Screening;

/// <summary>Bank list types (docs/decisions.md#sources-and-list-types). UNKNOWN: an unmapped source category, left for the reviewer.</summary>
public enum ListType { Sanction, Pep, Rca, Sie, OfficialWantedList, OtherOfficialList, AdverseMedia, BankInternalList, Unknown }

public enum ConditionStatus { Hit, NotHit, Unknown }

public enum ConditionBasis { Flag, CategoryMapping, Unmapped, PageReading }

public enum LegalStage { Unknown, Alleged, Indicted, Wanted, Convicted, Acquitted, Dismissed }

public enum AmlRelevance { Uncertain, Related, Unrelated }

/// <summary>SourceConditionResult (pipeline-api-and-batch.md#sourceconditionresult). Independent of identity.</summary>
public sealed record SourceCondition(
    [property: Description("名單類型")] ListType Type,
    [property: Description("條件狀態：HIT、NOT_HIT 或 UNKNOWN")] ConditionStatus Status,
    [property: Description("依據：旗標、類別對應或未對應")] ConditionBasis Basis,
    [property: Description("風險類別，見 /api/codes")] IReadOnlyList<string> RiskCategories,
    [property: Description("法律階段")] LegalStage LegalStage,
    [property: Description("與洗錢資恐的關聯")] AmlRelevance? AmlRelevance,
    [property: Description("名單條件規則版本")] string PolicyVersion,
    [property: Description("條件的理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("PEP 子類型，見 /api/codes")] string? PepType = null,
    [property: Description("制裁計畫")] string? Program = null,
    [property: Description("管轄地")] string? Jurisdiction = null,
    [property: Description("法律階段的依據規則，見 /api/codes")] string? LegalStageBasis = null,
    [property: Description("各讀取者讀出的法律階段：規則與每個設定的法律階段模型（回答缺值者無階段）；未設定模型時省略")] IReadOnlyList<StageReaderResult>? StageReaders = null);

/// <summary>What one reader of the attached news read as the Profile person's legal stage (watchlist-and-adverse-information.md#three-readers).</summary>
public sealed record StageReaderResult(
    [property: Description("讀取者：rules（規則）、classifier（階段分類模型）或 llm（大型語言模型）")] string Reader,
    [property: Description("此讀取者讀出的法律階段；模型回答缺值時省略（STAGE_READER_NO_ANSWER），與回答 UNKNOWN 不同")] LegalStage? Stage,
    [property: Description("規則的依據，見 /api/codes；僅 rules 有")] string? Basis = null,
    [property: Description("模型引用的原文；沒有引文時省略")] string? Quote = null,
    [property: Description("去除空白後，引文是否出現在新聞原文中；沒有引文時省略")] bool? QuoteInText = null,
    [property: Description("讀的是第幾則附加新聞（依附加新聞順序，從 1 起）；只有一則時省略")] int? Item = null);

/// <summary>List-type determination and source conditions (docs/decisions.md#sources-and-list-types).</summary>
public static partial class SourceConditions
{
    public const string PolicyVersion = "source-policy-0.3";
    public const string SanctionMeasureNotConfirmed = "SANCTION_MEASURE_NOT_CONFIRMED";
    public const string UnmappedCategory = "UNMAPPED_CATEGORY";

    private const string PepCategory = "Politically Exposed";
    private const string RcaCategory = "Relative or Close Associate";
    private const string SipCategory = "Special Interest Person";

    private static readonly Dictionary<string, string> SipRiskCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Financial Crime"] = "FINANCIAL_CRIME",
        ["Tax Crime"] = "TAX_CRIME",
        ["Trafficking"] = "TRAFFICKING",
        ["Human Trafficking"] = "HUMAN_TRAFFICKING",
        ["Narcotics"] = "DRUG_TRAFFICKING",
        ["Drug Trafficking"] = "DRUG_TRAFFICKING",
        ["Organised Crime"] = "ORGANISED_CRIME",
        ["Terror"] = "TERRORISM",
        ["Terrorism"] = "TERRORISM",
        ["Corruption"] = "CORRUPTION",
        ["Bribery & Corruption"] = "BRIBERY",
        ["Money Laundering"] = "MONEY_LAUNDERING",
        ["Fraud"] = "FRAUD",
        ["War Crimes"] = "WAR_CRIMES",
        ["Cybercrime"] = "CYBERCRIME",
        ["Environmental Crime"] = "ENVIRONMENTAL_CRIME",
        ["Corporate Crime"] = "CORPORATE_CRIME",
    };

    private static readonly Dictionary<string, string> KeywordRiskCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fraud"] = "FRAUD",
        ["Tax Evasion"] = "TAX_EVASION",
        ["Bribery"] = "BRIBERY",
        ["Corruption"] = "CORRUPTION",
        ["Forgery"] = "FORGERY",
        ["Breach of Trust"] = "BREACH_OF_TRUST",
        ["Money Laundering"] = "MONEY_LAUNDERING",
    };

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
        var mapped = profile.Categories.Select(MapCategory).Distinct().ToList();
        var decided = new List<Decision>();
        if (!flags.AllMissing) DecideFromFlags(decided, profile, mapped, flags);
        DecideFromUnflaggedCategories(decided, mapped, flags);
        DecideRca(decided, mapped, flags, isRca);
        var conflict = !flags.AllMissing && FlagsContradictCategories(decided, mapped);
        var risks = AdverseMediaRiskCategories(profile);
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
                PepType = PepType(profile, t, today),
                ReasonCodes = OutsideStatutoryScope(profile) ? [RcaOutsideStatutoryScope] : [],
            },
            ListType.Unknown => new SourceCondition(t, ConditionStatus.Unknown, ConditionBasis.Unmapped, [], LegalStage.Unknown, null, PolicyVersion, []),
            _ => Hit(t),
        };

    private static SourceCondition AdverseMedia(SourceProfile profile, IReadOnlyList<string> risks, IReadOnlyList<string> news, IReadOnlyList<IStageReader> stageReaders)
    {
        var c = Hit(ListType.AdverseMedia) with
        {
            RiskCategories = risks,
            AmlRelevance = Relevance(risks, news.Count == 0 ? null : string.Join("\n\n", news), profile),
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
            && person.Party is Explanation.NewsParty.Victim or Explanation.NewsParty.Official;
        var status = rulesReadNonSuspect ? ConditionStatus.NotHit : person.Stage == LegalStage.Unknown ? ConditionStatus.Unknown : ConditionStatus.Hit;
        var codes = person.StageReasonCodes.Append(status switch
        {
            ConditionStatus.NotHit => PagePersonNotSuspect,
            ConditionStatus.Unknown when person.StageReasonCodes.Count == 0 => PageStageNotRead,
            _ => null,
        }).OfType<string>().ToList();
        return
        [
            new(ListType.AdverseMedia, status, ConditionBasis.PageReading, [], person.Stage, Relevance([], text, profile), PolicyVersion, codes,
                LegalStageBasis: person.StageBasis, StageReaders: person.StageReaders),
        ];
    }

    private static List<string> AdverseMediaRiskCategories(SourceProfile profile) =>
        SipCrimeRisks(profile).Concat(KeywordRisks(profile)).Distinct().ToList();

    private static IEnumerable<string> SipCrimeRisks(SourceProfile profile)
    {
        foreach (var c in profile.Categories)
            if (MapCategory(c) == ListType.AdverseMedia && c.Subcategory is { } sub && SipRiskCategories.TryGetValue(sub, out var r))
                yield return r;
    }

    private static IEnumerable<string> KeywordRisks(SourceProfile profile) =>
        profile.Keywords.Select(k => KeywordRiskCategories.GetValueOrDefault(k)).OfType<string>();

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

    // ponytail: PEP subtypes read from the category's subcategory text; the approved source fields arrive with GC-04.
    private static string? PepType(SourceProfile p, ListType type, DateOnly today)
    {
        bool Says(params string[] words) => Subcategories(p, type).Any(s => words.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if (!OutsideStatutoryScope(p) && Says("Family", "Relative", "Spouse", "Child", "Parent", "Sibling")) return PepFamily;
        if (Says("Associate")) return PepCloseAssociate;
        if (type == ListType.Rca) return RcaUnconfirmed;
        return IsFormerPep(p, ownRoles: true, today) ? FormerPep : null;
    }

    private static IEnumerable<string> Subcategories(SourceProfile p, ListType type)
    {
        var prefix = type == ListType.Pep ? PepCategory : RcaCategory;
        return p.Categories.Where(c => c.Category.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(c => c.Subcategory).OfType<string>();
    }

    private static IEnumerable<string> PepAndRcaSubcategories(SourceProfile p) =>
        Subcategories(p, ListType.Pep).Concat(Subcategories(p, ListType.Rca));

    /// <summary>
    /// A PEP who has left office (認定標準第 5 條): a Former or Inactive subcategory or, for the PEP's own Profile, every
    /// role ended; an RCA's own roles say nothing about the PEP's office. Still a HIT; lasting influence is the
    /// FORMER_PEP_INFLUENCE pending check, with no fixed cooling-off period.
    /// </summary>
    // ponytail: "every role ended" reads all roles, not only public functions; approved PEP role fields arrive with GC-04.
    public static bool IsFormerPep(SourceProfile p, bool ownRoles, DateOnly asOf) =>
        HasFormerSubcategory(p) || (ownRoles && AllRolesEndedBefore(p, asOf));

    private static bool HasFormerSubcategory(SourceProfile p) =>
        PepAndRcaSubcategories(p).Any(s => s.Contains("Former", StringComparison.OrdinalIgnoreCase) || s.Contains("Inactive", StringComparison.OrdinalIgnoreCase));

    private static bool AllRolesEndedBefore(SourceProfile p, DateOnly today) =>
        p.Roles.Count > 0 && p.Roles.All(r => r.To is { } to && to.LatestDay < today);

    // ponytail: relation words in the subcategory text. 認定標準第 6 條 family: first-degree relatives by blood or marriage,
    // siblings, spouse or cohabiting partner, and the spouse's siblings. A named relation beyond that (cousin, uncle,
    // grandchild …) is outside the statutory scope; an unnamed "Family Member" / "Relative" is not judged here.
    private static readonly string[] OutsideScopeRelations =
        ["Cousin", "Uncle", "Aunt", "Nephew", "Niece", "Grand", "堂兄", "堂弟", "堂姊", "堂姐", "堂妹", "表兄", "表弟", "表姊", "表姐", "表妹", "表親",
        "叔", "伯父", "伯母", "姑", "舅", "姨", "姪", "甥", "祖父", "祖母", "孫"];

    private static bool OutsideStatutoryScope(SourceProfile p) =>
        PepAndRcaSubcategories(p).Any(s => OutsideScopeRelations.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));

    // ponytail: controlled conduct lists. Only UNRELATED is extracted, and only when the source states both a conduct that
    // is no predicate offence and a jurisdiction; RELATED is left to the reviewer, as GC-02 and GC-11 keep UNCERTAIN.
    // Predicate offences follow 洗錢防制法第 3 條 (minimum sentence of six months or more, plus the listed statutes).
    private static readonly string[] PredicateConduct =
    [
        "詐欺", "詐騙", "詐貸", "詐取", "洗錢", "逃漏稅", "逃稅", "貪污", "賄賂", "收賄", "行賄", "背信", "侵占", "毒品", "販毒", "走私",
        "人口販運", "組織犯罪", "恐怖", "內線交易", "操縱股價", "地下匯兌", "吸金", "銀行法", "不實發票", "假發票", "偽造",
        "殺人", "強盜", "搶奪", "擄人勒贖", "恐嚇取財", "竊盜", "槍砲", "妨害性自主", "強制性交", "證券交易法", "證交法", "智慧財產",
        "著作權", "商標",
        "fraud", "laundering", "bribery", "corruption", "trafficking", "tax evasion", "murder", "robbery", "kidnap", "extortion",
        "theft", "firearm", "sexual assault", "securities",
    ];

    // 刑法 185-3 II, 185-4: these consequences carry six months or more, so they are predicate offences whatever the conduct.
    private static readonly string[] SeriousConsequence = ["致死", "致人於死", "致重傷", "逃逸", "hit-and-run", "death"];

    private static readonly string[] NonPredicateConduct =
    [
        "酒駕", "酒後駕車", "交通事故", "過失傷害", "傷害罪", "妨害名譽", "誹謗", "公然侮辱", "性騷擾", "家暴",
        "drunk driving", "defamation", "traffic accident",
    ];

    /// <summary>Article 22 ② input: UNRELATED needs a jurisdiction and non-predicate conduct by the named Profile person.</summary>
    private static AmlRelevance Relevance(IReadOnlyList<string> risks, string? news, SourceProfile p)
    {
        var hasPredicateRiskCategory = risks.Count > 0;
        if (news is null || hasPredicateRiskCategory) return AmlRelevance.Uncertain;
        var statesJurisdiction = (p.AllegationCountries ?? []).Count > 0 || Dateline().IsMatch(news);
        var mentionsPredicateOffence = PredicateConduct.Concat(SeriousConsequence).Any(w => news.Contains(w, StringComparison.OrdinalIgnoreCase));
        var personNamedInNonPredicateConduct = CjkText.Sentences(news).Where(s => StageText.MentionsAnyName(s, p.Names))
            .Any(s => NonPredicateConduct.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
        return statesJurisdiction && personNamedInNonPredicateConduct && !mentionsPredicateOffence ? AmlRelevance.Unrelated : AmlRelevance.Uncertain;
    }

    /// <summary>An ADVERSE_MEDIA condition about conduct unrelated to money laundering (Article 22 ②): it is set aside.</summary>
    internal static bool IsUnrelatedAdverseMedia(SourceCondition c) => c.Type == ListType.AdverseMedia && c.AmlRelevance == AmlRelevance.Unrelated;

    // "〔記者丙／台北報導〕", "（中央社台北6日電）": the report states where it happened.
    [GeneratedRegex("／\\p{IsCJKUnifiedIdeographs}{2,4}報導|中央社\\p{IsCJKUnifiedIdeographs}{2,4}\\d{1,2}日電")]
    private static partial Regex Dateline();

    private static ListType MapCategory(SourceCategory c)
    {
        var cat = c.Category;
        if (cat.StartsWith(SipCategory, StringComparison.OrdinalIgnoreCase)) return SipListType(c.Subcategory);
        if (cat.StartsWith(PepCategory, StringComparison.OrdinalIgnoreCase)) return ListType.Pep;
        if (cat.StartsWith(RcaCategory, StringComparison.OrdinalIgnoreCase)) return ListType.Rca;
        if (cat.StartsWith("Sanction", StringComparison.OrdinalIgnoreCase)) return ListType.Sanction;
        if (cat.StartsWith("State Owned", StringComparison.OrdinalIgnoreCase) || cat.StartsWith("State Invested", StringComparison.OrdinalIgnoreCase)) return ListType.Sie;
        if (cat.StartsWith("Adverse Media", StringComparison.OrdinalIgnoreCase)) return ListType.AdverseMedia;
        if (NamesOfficialList(cat)) return ListType.OtherOfficialList;
        return ListType.Unknown;
    }

    private static ListType SipListType(string? subcategory) => subcategory switch
    {
        null => ListType.Unknown,
        var s when NamesOfficialList(s) => ListType.OtherOfficialList,
        var s when SipRiskCategories.ContainsKey(s) => ListType.AdverseMedia,
        _ => ListType.Unknown,
    };

    private static bool NamesOfficialList(string s) =>
        s.Contains("Official List", StringComparison.OrdinalIgnoreCase) || s.Contains("Exclusion List", StringComparison.OrdinalIgnoreCase);

    private static bool IsActive(OfficialListEntry e) => e.Status.Equals("Active", StringComparison.OrdinalIgnoreCase);

    private static bool IsActiveWantedList(OfficialListEntry? e) =>
        e is not null && IsActive(e)
        && (e.List.Contains("Wanted", StringComparison.OrdinalIgnoreCase) || e.List.Contains("通緝", StringComparison.Ordinal));
}
