using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases;

internal sealed record RaisedAlert(ScreenedPair Pair, IReadOnlyList<SourceCondition> Conditions, int CandidateRows = 0)
{
    public Alert Decide(IdentityRules rules)
    {
        var identity = IdentityDecisionPolicy.Decide(Pair, rules);
        var assessed = AssessmentPolicy.Assess(Conditions, identity);
        return new(Pair.Profile, CandidateRows, Conditions, identity, assessed.Result, assessed.Priority, assessed.ReasonCodes, assessed.Leaning,
            DispositionPolicy.Recommend(Pair, Conditions, identity));
    }
}

public sealed record Alert(
    [property: Description("名單（讀入時的結構化內容）")] SourceProfile Profile,
    [property: Description("疑似名單表中合併為此警示的列數；網頁（WEB:）與裁判書（JY:）的人物、只由名單搜尋找到的名單為 0")] int CandidateRows,
    [property: Description("名單條件")] IReadOnlyList<SourceCondition> Conditions,
    [property: Description("身分判斷與證據")] IdentityResult Identity,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("待審核組合的傾向（只在 REVIEW 旁）：TOWARD_NO_MATCH 寫成不符合（待審核）、TOWARD_MATCH 寫成符合（待審核），結果仍為 REVIEW；其餘為 NONE")] Leaning Leaning,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition)
{
    public bool LeavesNothingToReview() =>
        PairResult == ScreeningAssessment.NotApplicable || (PairResult == ScreeningAssessment.NoHit && Identity.IsExcludedByAutomaticRule());

    public bool StageAnswerMissing() => Conditions.Any(condition => condition.StageAnswerMissing());

    public IEnumerable<PairChange> ChangesSince(Alert? earlier)
    {
        var key = Profile.ProfileKey;
        if (earlier is null)
        {
            yield return new(key, PairChangeKind.Added, null, EnumCodes.Code(PairResult), ToLeaning: Leaning);
            yield break;
        }
        if (earlier.PairResult != PairResult)
            yield return new(key, PairChangeKind.ResultChanged, EnumCodes.Code(earlier.PairResult), EnumCodes.Code(PairResult), earlier.Leaning, Leaning);
        if (earlier.Identity.Decision != Identity.Decision)
            yield return new(key, PairChangeKind.IdentityChanged, EnumCodes.Code(earlier.Identity.Decision), EnumCodes.Code(Identity.Decision));
        var (was, now) = (earlier.ReasonsBesideTheLeaning(), ReasonsBesideTheLeaning());
        if (!was.SequenceEqual(now)) yield return new(key, PairChangeKind.ReasonsChanged, string.Join(",", was), string.Join(",", now));
    }

    private List<string> ReasonsBesideTheLeaning() => [.. Identity.ReasonCodes.Concat(PairReasonCodes).Where(code => code != AssessmentPolicy.LeaningCode(Leaning))];
}
