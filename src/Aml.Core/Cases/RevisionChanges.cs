using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public enum PairChangeKind { Added, Removed, ResultChanged, IdentityChanged, ReasonsChanged }

public sealed record PairChange(
    [property: Description("名單鍵")] ProfileKey ProfileKey,
    [property: Description("變更種類")] PairChangeKind Kind,
    [property: Description("變更前")] string? From,
    [property: Description("變更後")] string? To,
    [property: Description("變更前的結果的傾向（只在 REVIEW 旁，否則 NONE）")] Leaning FromLeaning = Leaning.None,
    [property: Description("變更後的結果的傾向（只在 REVIEW 旁，否則 NONE）")] Leaning ToLeaning = Leaning.None)
{
    public ScreeningAssessment? ResultIn(string? value) =>
        Kind is PairChangeKind.Added or PairChangeKind.Removed or PairChangeKind.ResultChanged
            && value is not null && EnumCodes.TryParseCode<ScreeningAssessment>(value, out var result) ? result : null;
}

public static class RevisionChanges
{
    public static IReadOnlyList<PairChange> Compare(CaseAnalysis? effective, CaseAnalysis current)
    {
        var before = (effective?.Alerts ?? []).ToDictionary(alert => alert.Profile.ProfileKey);
        var after = current.Alerts.ToDictionary(alert => alert.Profile.ProfileKey);
        var removed = before.Where(x => !after.ContainsKey(x.Key) && !current.NotEvaluatedProfiles.Contains(x.Key))
            .Select(x => new PairChange(x.Key, PairChangeKind.Removed, EnumCodes.Code(x.Value.PairResult), null, x.Value.Leaning));
        return [.. after.SelectMany(x => x.Value.ChangesSince(before.GetValueOrDefault(x.Key))), .. removed];
    }
}
