using System.ComponentModel;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.Cases.Assessment;

public enum Recommendation { OnList, NotOnList }

public sealed record DispositionRecommendation(
    [property: Description("建議：ON_LIST 或 NOT_ON_LIST；無法判定時為 null")] Recommendation? Recommendation,
    [property: Description("第 22 條理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("尚未執行的查核事項")] IReadOnlyList<string> PendingVerifications)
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

    private enum Nationality { Taiwan, Foreign, Unknown }

    public static DispositionRecommendation Recommend(ScreenedPair pair, IReadOnlyList<SourceCondition> conditions, IdentityResult identity)
    {
        var pending = PendingVerifications(pair, conditions);
        var reasons = new List<string>();

        var counted = conditions.Where(c => !c.IsUnrelatedAdverseMedia()).ToList();
        if (counted.Count < conditions.Count) reasons.Add(AdverseUnrelated);

        if (identity.Decision == IdentityDecision.NoMatch)
            return new(Recommendation.NotOnList, [.. reasons, IdentityNoMatch], pending);

        if (identity.Decision == IdentityDecision.Match) return MatchRecommendation(counted, reasons, pending);

        var possiblePep = RaisesPossiblePep(conditions, counted);
        var nationalities = (Classify(pair.Subject.StatedNationalities), Classify(pair.Profile.StatedCitizenship));
        if (possiblePep && nationalities is (Nationality.Foreign, Nationality.Foreign)) return new(Recommendation.OnList, [.. reasons, ForeignPepPresumption], pending);
        if (possiblePep && nationalities is (not Nationality.Taiwan, not Nationality.Taiwan)) pending = [ConfirmNationality, .. pending];

        if (reasons.Count > 0 && !counted.Exists(c => c.IsRaised()))
            return new(Recommendation.NotOnList, reasons, pending);

        if (identity.LacksSupportAndDirectIdentifier()) reasons.Add(Ruling20261014MayApply);

        return new(null, [.. reasons, NotDetermined], pending);
    }

    private static DispositionRecommendation MatchRecommendation(List<SourceCondition> counted, List<string> reasons, List<string> pending)
    {
        if (counted.Any(c => c.Status == ConditionStatus.Hit)) return new(Recommendation.OnList, [.. reasons, IdentityMatch], pending);
        return counted.Exists(c => c.IsRaised())
            ? new(null, [.. reasons, NotDetermined], pending)
            : new(Recommendation.NotOnList, [.. reasons, NoConditionHit], pending);
    }

    private static Nationality Classify(StatedCountries stated)
    {
        var codes = stated.Codes;
        if (codes.Count == 0 || !stated.ReadWhole) return Nationality.Unknown;
        return codes.Contains(CountryCode.Taiwan) ? Nationality.Taiwan : Nationality.Foreign;
    }

    private static bool RaisesPossiblePep(IReadOnlyList<SourceCondition> all, IReadOnlyList<SourceCondition> counted)
    {
        var pepFlagSaysNo = all.Any(c => c.Type == ListType.Pep && !c.IsRaised() && c.Basis == ConditionBasis.Flag);
        var raised = counted.Where(c => c.IsRaised());
        return raised.Any(c => c.Type == ListType.Pep || (!pepFlagSaysNo && c.Type == ListType.Unknown && c.ReasonCodes.Contains(SourceConditions.UnmappedCategory)));
    }

    private static List<string> PendingVerifications(ScreenedPair pair, IReadOnlyList<SourceCondition> conditions)
    {
        var profile = pair.Profile;
        bool Raised(ListType t) => conditions.Any(c => c.Type == t && c.IsRaised());
        bool RaisedOrUnmapped(ListType t) => Raised(t) || Raised(ListType.Unknown);
        var formerPepInfluence = (Raised(ListType.Pep) && PepScope.IsFormerPep(profile, pair.AsOf)) || (Raised(ListType.Rca) && PepScope.HasFormerSubcategory(profile));
        var pepHitWithoutBirthDate = conditions.Any(c => c.Type == ListType.Pep && c.Status == ConditionStatus.Hit)
            && conditions.All(c => c.Type != ListType.Rca) && profile.DatesOfBirth.Count == 0;

        var verifications = new List<string>();
        if (RaisedOrUnmapped(ListType.Pep)) verifications.Add(EmploymentRelevance);
        if (formerPepInfluence) verifications.Add(FormerPepInfluence);
        if (RaisedOrUnmapped(ListType.AdverseMedia)) verifications.Add(RegionRelevance);
        if (pepHitWithoutBirthDate) verifications.Add(IdentityCheck);
        if (profile.IsPersonRecord && (pair.News.Count > 0 || RaisedOrUnmapped(ListType.AdverseMedia))) verifications.Add(JudgmentPartyIdentity);
        return verifications;
    }
}
