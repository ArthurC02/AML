using System.ComponentModel;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.Cases.Assessment;

public enum Recommendation { OnList, NotOnList }

/// <summary>Advisory (docs/feature/watchlist-and-adverse-information.md#disposition-recommendation); it never changes a decision.</summary>
public sealed record DispositionRecommendation(
    [property: Description("建議：ON_LIST 或 NOT_ON_LIST；無法判定時為 null")] Recommendation? Recommendation,
    [property: Description("第 22 條理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("尚未執行的查核事項")] IReadOnlyList<string> PendingChecks)
{
    [property: Description("永遠為 true：建議僅供參考")]
    public bool Advisory { get; init; } = true;
}

public static class DispositionPolicy
{
    public const string ForeignPepPresumption = "ART22_FOREIGN_PEP_PRESUMPTION";
    public const string AdverseUnrelated = "ART22_ADVERSE_UNRELATED";
    public const string IdentityNoMatch = "ART22_IDENTITY_NO_MATCH";
    public const string IdentityMatch = "ART22_IDENTITY_MATCH";
    public const string NoConditionHit = "ART22_NO_CONDITION_HIT";
    public const string NotDetermined = "ART22_NOT_DETERMINED";
    public const string Ruling20261014MayApply = "ART22_RULING_20261014_MAY_APPLY";

    public const string ConfirmNationality = "CONFIRM_NATIONALITY";
    public const string EmploymentRelevance = "EMPLOYMENT_RELEVANCE";
    public const string RegionRelevance = "REGION_RELEVANCE";
    public const string IdentityCheck = "IDENTITY_CHECK";
    public const string JudgmentPartyIdentity = "JUDGMENT_PARTY_IDENTITY";
    public const string FormerPepInfluence = "FORMER_PEP_INFLUENCE";

    private const string TaiwanCode = "TW";

    private enum Nationality { Taiwan, Foreign, Unknown }

    public static DispositionRecommendation Recommend(ScreenedSubject s, SourceProfile p, IReadOnlyList<SourceCondition> conditions,
        IdentityResult identity, bool hasNews, DateOnly asOf)
    {
        var pending = PendingChecks(p, conditions, hasNews, asOf);
        var reasons = new List<string>();

        // Article 22 ②
        var counted = conditions.Where(c => !PredicateOffences.IsUnrelatedAdverseMedia(c)).ToList();
        if (counted.Count < conditions.Count) reasons.Add(AdverseUnrelated);

        if (identity.Decision == IdentityDecision.NoMatch)
            return new(Recommendation.NotOnList, [.. reasons, IdentityNoMatch], pending);

        // Default rows for a MATCH; ① is a presumption for insufficient data and never applies to one.
        if (identity.Decision == IdentityDecision.Match) return MatchRecommendation(conditions, counted, reasons, pending);

        // Article 22 ①, on nationality-labelled fields only.
        PepNationalities? nationalities = RaisesPossiblePep(conditions, counted) ? PepNationalities.Of(s, p) : null;
        if (nationalities is { BothForeign: true }) return new(Recommendation.OnList, [.. reasons, ForeignPepPresumption], pending);
        if (nationalities is { NeitherTaiwan: true }) pending = [ConfirmNationality, .. pending];

        if (reasons.Count > 0 && counted.All(c => c.Status == ConditionStatus.NotHit))
            return new(Recommendation.NotOnList, reasons, pending);

        if (MayFallUnderRuling20261014(identity)) reasons.Add(Ruling20261014MayApply);

        // Article 22 ③
        return new(null, [.. reasons, NotDetermined], pending);
    }

    private static DispositionRecommendation MatchRecommendation(IReadOnlyList<SourceCondition> conditions, List<SourceCondition> counted, List<string> reasons,
        List<string> pending) =>
        counted.Any(c => c.Status == ConditionStatus.Hit) ? new(Recommendation.OnList, [.. reasons, IdentityMatch], pending)
        : conditions.Count > 0 && counted.All(c => c.Status == ConditionStatus.NotHit) ? new(Recommendation.NotOnList, [.. reasons, NoConditionHit], pending)
        : new(null, [.. reasons, NotDetermined], pending);

    private readonly record struct PepNationalities(Nationality Subject, Nationality Profile)
    {
        public static PepNationalities Of(ScreenedSubject s, SourceProfile p) =>
            new(Classify(s.Nationalities, s.Findings, FieldLabels.Nationality), Classify(p.Citizenship, p.Findings, "Citizenship"));

        public bool BothForeign => Subject == Nationality.Foreign && Profile == Nationality.Foreign;

        public bool NeitherTaiwan => Subject != Nationality.Taiwan && Profile != Nationality.Taiwan;
    }

    private static bool RaisesPossiblePep(IReadOnlyList<SourceCondition> all, IReadOnlyList<SourceCondition> counted)
    {
        var pepFlagSaysNo = all.Any(c => c.Type == ListType.Pep && c.Status == ConditionStatus.NotHit && c.Basis == ConditionBasis.Flag);
        bool IsUnmappedCategory(SourceCondition c) => c.Type == ListType.Unknown && c.ReasonCodes.Contains(SourceConditions.UnmappedCategory);
        return counted.Any(c => c.Status != ConditionStatus.NotHit && (c.Type == ListType.Pep || (IsUnmappedCategory(c) && !pepFlagSaysNo)));
    }

    // Flagged, not applied: the 2026-10-14 ruling also needs a likelihood below 65%, and there is none (GC-12, open question).
    private static bool MayFallUnderRuling20261014(IdentityResult identity) =>
        identity.Stage3Row == Stage3Rows.NoSupport && identity.ReasonCodes.Contains(ReasonCodes.NoBilateralDirectIdentifier);

    private static Nationality Classify(IReadOnlyList<string> codes, IReadOnlyList<string> findings, string field)
    {
        var unmappedToCountry = findings.Any(f => f.StartsWith($"{Findings.Ambiguous}:{field}", StringComparison.Ordinal));
        var handBuiltNonAlpha2 = codes.Any(c => c.Length != 2);
        return codes.Count == 0 || handBuiltNonAlpha2 || unmappedToCountry ? Nationality.Unknown
            : codes.Contains(TaiwanCode) ? Nationality.Taiwan
            : Nationality.Foreign;
    }

    private static List<string> PendingChecks(SourceProfile p, IReadOnlyList<SourceCondition> conditions, bool hasNews, DateOnly today)
    {
        bool RaisedOrUnmapped(ListType t) => conditions.Any(c => c.Status != ConditionStatus.NotHit && (c.Type == t || c.Type == ListType.Unknown));
        bool Raised(ListType t) => conditions.Any(c => c.Type == t && c.Status != ConditionStatus.NotHit);
        // 認定標準第 5、8 條: a former PEP's influence, also through family and associates, is assessed with no fixed period.
        var formerPepInfluence = (Raised(ListType.Pep) && PepScope.IsFormerPep(p, ownRoles: true, today))
            || (Raised(ListType.Rca) && PepScope.IsFormerPep(p, ownRoles: false, today));
        var pepHitWithoutBirthDate = conditions.Any(c => c.Type == ListType.Pep && c.Status == ConditionStatus.Hit)
            && conditions.All(c => c.Type != ListType.Rca) && p.DatesOfBirth.Count == 0;
        var isPerson = p.IsPersonRecord;

        var checks = new List<string>();
        if (RaisedOrUnmapped(ListType.Pep)) checks.Add(EmploymentRelevance);
        if (formerPepInfluence) checks.Add(FormerPepInfluence);
        if (RaisedOrUnmapped(ListType.AdverseMedia)) checks.Add(RegionRelevance);
        if (pepHitWithoutBirthDate) checks.Add(IdentityCheck);
        if (isPerson && (hasNews || RaisedOrUnmapped(ListType.AdverseMedia))) checks.Add(JudgmentPartyIdentity);
        return checks;
    }
}
