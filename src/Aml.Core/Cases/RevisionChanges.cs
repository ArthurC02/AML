using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases;

public sealed record PairSnapshot(ProfileKey ProfileKey, ScreeningAssessment PairResult, IdentityDecision IdentityDecision, IReadOnlyList<string> ReasonCodes);

public enum PairChangeKind { Added, Removed, ResultChanged, IdentityChanged, ReasonsChanged }

public sealed record PairChange(
    [property: Description("名單編號")] string ProfileId,
    [property: Description("名單鍵")] ProfileKey ProfileKey,
    [property: Description("變更種類")] PairChangeKind Kind,
    [property: Description("變更前")] string? From,
    [property: Description("變更後")] string? To);

// The changes of a revision against the Case's last effective one: every difference is listed; none after an unchanged
// re-analysis is the Re-adjudication Stability signal.
public static class RevisionChanges
{
    /// <summary>Null for any other value, a missing one or a code that is no result.</summary>
    public static ScreeningAssessment? Result(PairChange change, string? value) =>
        change.Kind is PairChangeKind.Added or PairChangeKind.Removed or PairChangeKind.ResultChanged
            && value is not null && EnumCodes.TryParseCode<ScreeningAssessment>(value, out var result) ? result : null;

    public static IReadOnlyList<PairSnapshot> Snapshot(CaseAnalysis a) =>
        a.Hits.Select(h => new PairSnapshot(h.Profile.ProfileKey, h.PairResult, h.Identity.Decision,
            h.Identity.ReasonCodes.Concat(h.PairReasonCodes).ToList())).ToList();

    public static IReadOnlyList<PairChange> Compare(IReadOnlyList<PairSnapshot> previous, IReadOnlyList<PairSnapshot> current)
    {
        var before = previous.ToDictionary(p => p.ProfileKey);
        var after = current.ToDictionary(p => p.ProfileKey);
        var changed = after.SelectMany(x => Changes(x.Key, before.GetValueOrDefault(x.Key), x.Value));
        var removed = before.Where(x => !after.ContainsKey(x.Key)).Select(x => Change(x.Key, PairChangeKind.Removed, EnumCodes.Code(x.Value.PairResult), null));
        return changed.Concat(removed).ToList();
    }

    private static IEnumerable<PairChange> Changes(ProfileKey key, PairSnapshot? was, PairSnapshot now)
    {
        if (was is null)
        {
            yield return Change(key, PairChangeKind.Added, null, EnumCodes.Code(now.PairResult));
            yield break;
        }
        if (was.PairResult != now.PairResult) yield return Change(key, PairChangeKind.ResultChanged, EnumCodes.Code(was.PairResult), EnumCodes.Code(now.PairResult));
        if (was.IdentityDecision != now.IdentityDecision) yield return Change(key, PairChangeKind.IdentityChanged, EnumCodes.Code(was.IdentityDecision), EnumCodes.Code(now.IdentityDecision));
        if (!was.ReasonCodes.SequenceEqual(now.ReasonCodes)) yield return Change(key, PairChangeKind.ReasonsChanged, string.Join(",", was.ReasonCodes), string.Join(",", now.ReasonCodes));
    }

    private static PairChange Change(ProfileKey key, PairChangeKind kind, string? from, string? to) => new(key.Id, key, kind, from, to);
}
