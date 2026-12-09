using System.ComponentModel;
using Aml.Core.Assessment;
using Aml.Core.Identity;
using Aml.Core.Retrieval;
using Aml.Core.Shared;

namespace Aml.Core.Cases;

public sealed record PairSnapshot(string ProfileKey, ScreeningAssessment PairResult, IdentityDecision IdentityDecision, IReadOnlyList<string> ReasonCodes);

public enum PairChangeKind { Added, Removed, ResultChanged, IdentityChanged, ReasonsChanged }

public sealed record PairChange(
    [property: Description("名單編號")] string ProfileId,
    [property: Description("名單鍵")] string ProfileKey,
    [property: Description("變更種類")] PairChangeKind Kind,
    [property: Description("變更前")] string? From,
    [property: Description("變更後")] string? To);

// The changes of a revision against the Case's last effective one: every difference is listed; none after an unchanged
// re-analysis is the Re-adjudication Stability signal.
public static class RevisionChanges
{
    /// <summary>
    /// The pair result a change's from or to holds: an added pair's to, a removed pair's from and both sides of a result
    /// change (Compare writes them from PairResult); null for any other value, a missing one or a code that is no result.
    /// </summary>
    public static ScreeningAssessment? Result(PairChange change, string? value) =>
        change.Kind is PairChangeKind.Added or PairChangeKind.Removed or PairChangeKind.ResultChanged
            && value is not null && EnumCodes.TryParseCode<ScreeningAssessment>(value, out var result) ? result : null;

    public static IReadOnlyList<PairSnapshot> Snapshot(CaseAnalysis a) =>
        a.Hits.Select(h => new PairSnapshot(h.Profile.ProfileKey, h.PairResult, h.Identity.Decision,
            h.Identity.ReasonCodes.Concat(h.PairReasonCodes).ToList())).ToList();

    public static IReadOnlyList<PairChange> Compare(IReadOnlyList<PairSnapshot> previous, IReadOnlyList<PairSnapshot> current)
    {
        var changes = new List<PairChange>();
        var before = previous.ToDictionary(p => p.ProfileKey);
        var after = current.ToDictionary(p => p.ProfileKey);

        foreach (var (key, now) in after)
        {
            PairChange Change(PairChangeKind kind, string? from, string? to) => new(ProfileKeys.IdOf(key), key, kind, from, to);
            if (!before.TryGetValue(key, out var was)) { changes.Add(Change(PairChangeKind.Added, null, EnumCodes.Code(now.PairResult))); continue; }
            if (was.PairResult != now.PairResult) changes.Add(Change(PairChangeKind.ResultChanged, EnumCodes.Code(was.PairResult), EnumCodes.Code(now.PairResult)));
            if (was.IdentityDecision != now.IdentityDecision) changes.Add(Change(PairChangeKind.IdentityChanged, EnumCodes.Code(was.IdentityDecision), EnumCodes.Code(now.IdentityDecision)));
            if (!was.ReasonCodes.SequenceEqual(now.ReasonCodes)) changes.Add(Change(PairChangeKind.ReasonsChanged, string.Join(",", was.ReasonCodes), string.Join(",", now.ReasonCodes)));
        }
        foreach (var (key, was) in before)
            if (!after.ContainsKey(key)) changes.Add(new(ProfileKeys.IdOf(key), key, PairChangeKind.Removed, EnumCodes.Code(was.PairResult), null));
        return changes;
    }
}
