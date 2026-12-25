using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

/// <param name="ReasonCodes">Without the leaning's code: the leaning is kept beside the result.</param>
public sealed record PairSnapshot(ProfileKey ProfileKey, ScreeningAssessment PairResult, Leaning Leaning, IdentityDecision IdentityDecision, IReadOnlyList<string> ReasonCodes);

public enum PairChangeKind { Added, Removed, ResultChanged, IdentityChanged, ReasonsChanged }

public sealed record PairChange(
    [property: Description("名單編號")] ProfileId ProfileId,
    [property: Description("名單鍵")] ProfileKey ProfileKey,
    [property: Description("變更種類")] PairChangeKind Kind,
    [property: Description("變更前")] string? From,
    [property: Description("變更後")] string? To,
    [property: Description("變更前的結果的傾向（只在 REVIEW 旁，否則 NONE）")] Leaning FromLeaning = Leaning.None,
    [property: Description("變更後的結果的傾向（只在 REVIEW 旁，否則 NONE）")] Leaning ToLeaning = Leaning.None);

// The changes of a revision against the Case's last effective one: every difference is listed; none after an unchanged
// re-analysis is the Re-adjudication Stability signal. The leaning's own pair code is no reason change: it changes only the wording.
public static class RevisionChanges
{
    /// <summary>Null for any other value, a missing one or a code that is no result.</summary>
    public static ScreeningAssessment? Result(PairChange change, string? value) =>
        change.Kind is PairChangeKind.Added or PairChangeKind.Removed or PairChangeKind.ResultChanged
            && value is not null && EnumCodes.TryParseCode<ScreeningAssessment>(value, out var result) ? result : null;

    public static IReadOnlyList<PairSnapshot> Snapshot(CaseAnalysis a) =>
        a.Hits.Select(h => new PairSnapshot(h.Profile.ProfileKey, h.PairResult, h.Leaning, h.Identity.Decision,
            h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Where(c => c != AssessmentPolicy.LeaningCode(h.Leaning)).ToList())).ToList();

    /// <param name="notEvaluated">The current analysis could not evaluate these: their pairs are not removed.</param>
    public static IReadOnlyList<PairChange> Compare(IReadOnlyList<PairSnapshot> previous, IReadOnlyList<PairSnapshot> current, IReadOnlyList<ProfileKey> notEvaluated)
    {
        var before = previous.ToDictionary(p => p.ProfileKey);
        var after = current.ToDictionary(p => p.ProfileKey);
        var changed = after.SelectMany(x => Changes(x.Key, before.GetValueOrDefault(x.Key), x.Value));
        var removed = before.Where(x => !after.ContainsKey(x.Key) && !notEvaluated.Contains(x.Key)).Select(x => Change(x.Key, PairChangeKind.Removed, EnumCodes.Code(x.Value.PairResult), null, x.Value.Leaning));
        return changed.Concat(removed).ToList();
    }

    private static IEnumerable<PairChange> Changes(ProfileKey key, PairSnapshot? was, PairSnapshot now)
    {
        if (was is null)
        {
            yield return Change(key, PairChangeKind.Added, null, EnumCodes.Code(now.PairResult), toLeaning: now.Leaning);
            yield break;
        }
        if (was.PairResult != now.PairResult)
            yield return Change(key, PairChangeKind.ResultChanged, EnumCodes.Code(was.PairResult), EnumCodes.Code(now.PairResult), was.Leaning, now.Leaning);
        if (was.IdentityDecision != now.IdentityDecision) yield return Change(key, PairChangeKind.IdentityChanged, EnumCodes.Code(was.IdentityDecision), EnumCodes.Code(now.IdentityDecision));
        if (!was.ReasonCodes.SequenceEqual(now.ReasonCodes)) yield return Change(key, PairChangeKind.ReasonsChanged, string.Join(",", was.ReasonCodes), string.Join(",", now.ReasonCodes));
    }

    private static PairChange Change(ProfileKey key, PairChangeKind kind, string? from, string? to, Leaning fromLeaning = Leaning.None, Leaning toLeaning = Leaning.None) =>
        new(key.Id, key, kind, from, to, fromLeaning, toLeaning);
}
