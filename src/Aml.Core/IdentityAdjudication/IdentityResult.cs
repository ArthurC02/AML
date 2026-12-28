using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

public enum IdentityDecision { NoMatch, Review, ProbableMatch, Match }

public enum Assumption { Agree, Conflict }

public sealed record WouldChangeIf(
    [property: Description("假設的項目：IDENTITY_DOCUMENT 或 DATE_OF_BIRTH")] EvidenceGroup Field,
    [property: Description("假設相符（AGREE）或不一致（CONFLICT）")] Assumption Assumption,
    [property: Description("假設成立時的第三階段列號；完整出生日期衝突與身分證字號不符是第一階段硬衝突、證件直接相符與姓名與出生日期直接相符（MATCH）不經第三階段，皆為 null")] int? Stage3Row,
    [property: Description("假設成立時的身分判斷（不是對外結果）")] IdentityDecision Decision,
    [property: Description("假設成立時的理由碼")] string ReasonCode,
    [property: Description("中文說明")] string Text);

public sealed record IdentityResult : IReadBackWhole
{
    private IdentityResult(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IReadOnlyList<string> reasonCodes, int? stage3Row = null) =>
        (Evidence, ReasonCodes, Stage3Row) = (evidence, [.. reasonCodes], stage3Row);

    [Description("各證據群組的比對結果")]
    public IReadOnlyDictionary<EvidenceGroup, Evidence> Evidence { get; private init; }

    [Description("第一階段硬衝突代碼")]
    public string? HardConflict { get; private init; }

    [Description("第三階段決策表列號（1～6）；直接證件相符、硬衝突或非自然人規則時可能為 null")]
    public int? Stage3Row { get; private init; }

    [Description("身分判斷")]
    public IdentityDecision Decision { get; private init; }

    [Description("身分判斷的理由碼，第一個是決定的理由")]
    public IReadOnlyList<string> ReasonCodes { get; private init; }

    [Description("比對前視為缺漏的日期（不是真實日期，或晚於分析日）的 finding；沒有時為 null")]
    public IReadOnlyList<string>? Findings { get; init; }

    [Description("比對權重（Fellegi-Sunter）：每個比對到的證據群組一項權重（log2(m/u)，表示相符的層級最低為 0），總和不是機率；自然人受檢對象對人物記錄才有，其他為 null")]
    public MatchWeight? MatchWeight { get; private init; }

    [Description("出生日期、證件、性別、國籍中，名單有可比對的值而受檢對象未提供或無法使用的項目；自然人受檢對象對人物記錄才有，沒有這樣的項目時為 null。只供說明，不影響判斷")]
    public IReadOnlyList<EvidenceGroup>? MissingKeyFields { get; init; }

    [Description("很可能是同一人（PROBABLE_MATCH），憑唯一識別碼或強力佐證（第三階段第 2、3 列），且沒有任何阻擋自動 MATCH 的反證（組織記錄：沒有矛盾的其他識別碼）；只有此時待審核傾向符合")]
    public bool StrongWithoutConcludingRule { get; private init; }

    public static IdentityResult ExcludedByGate(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, string rule) =>
        new IdentityResult(evidence, [rule]) { HardConflict = rule }.On(IdentityBasis.ExcludedByGate);

    public static IdentityResult HeldByPendingRule(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, string rule) =>
        new IdentityResult(evidence, [rule]) { HardConflict = rule }.On(IdentityBasis.HeldByPendingRule);

    public static IdentityResult HeldForSourceQuality(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, string rule) =>
        new IdentityResult(evidence, [rule, IdentityBases.Downgrade]) { HardConflict = rule }.On(IdentityBasis.HeldForSourceQuality);

    public static IdentityResult HeldForSuspectRecord(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IReadOnlyList<string> notes) =>
        new IdentityResult(evidence, [IdentityBases.Downgrade, .. notes]).On(IdentityBasis.HeldForSourceQuality);

    public static IdentityResult MatchedDirectly(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, IdentityBasis rule) =>
        new IdentityResult(evidence, IdentityBases.ConcludingCodes(rule)).On(rule);

    public static IdentityResult AtStage3(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, int row, IReadOnlyList<string> reasonCodes) =>
        new IdentityResult(evidence, reasonCodes, row).On(IdentityBasis.Stage3);

    public static IdentityResult OnNonPersonRecord(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, string reason, int? row = null) =>
        new IdentityResult(evidence, [reason], row).On(IdentityBasis.NonPersonRecord);

    public IdentityResult MatchedByWeight(MatchWeight weight) => ConcludedByWeight(IdentityBasis.MatchByWeight, weight, row: null);

    public IdentityResult ExcludedByWeight(MatchWeight weight) => ConcludedByWeight(IdentityBasis.NoMatchByWeight, weight, Stage3Row);

    public IdentityResult Noting(IEnumerable<string> codes)
    {
        string[] notes = [.. codes.Where(c => !ReasonCodes.Contains(c))];
        return notes.Any(IdentityBases.Decides) ? throw Impossible() : (this with { ReasonCodes = [.. ReasonCodes, .. notes] }).On(Basis());
    }

    public IdentityResult WithNothingAgainst() =>
        this with { StrongWithoutConcludingRule = Decision == IdentityDecision.ProbableMatch && Stage3Rows.IsStrong(Stage3Row) };

    public IdentityResult Weighed(MatchWeight weight) => MatchWeight is null ? this with { MatchWeight = weight } : this;

    public IdentityBasis Basis() => IdentityBases.Of(Decision, HardConflict, ReasonCodes) ?? throw Impossible();

    public bool IsExcludedByAutomaticRule() => Basis() is IdentityBasis.ExcludedByGate or IdentityBasis.NoMatchByWeight;

    public string? ExcludingGateRule() => Decision == IdentityDecision.NoMatch ? HardConflict : null;

    public bool IsConcluded() => Decision is IdentityDecision.Match or IdentityDecision.NoMatch;

    public bool RestsOnPartialSupport() => Stage3Row == Stage3Rows.PartialSupport;

    public bool LeavesKeyFieldsOpen() =>
        Basis() is IdentityBasis.Stage3 or IdentityBasis.NoMatchByWeight && Stage3Row is >= Stage3Rows.StrongSupport and <= Stage3Rows.NoSupport;

    public bool LacksDirectIdentifier() => ReasonCodes.Contains(IdentityAdjudication.ReasonCodes.NoBilateralDirectIdentifier);

    public bool LacksSupportAndDirectIdentifier() => Stage3Rows.IsWithoutSupport(Stage3Row) && LacksDirectIdentifier();

    public bool IsReviewWithOnlyEvidenceAgainst() =>
        Decision == IdentityDecision.Review && ReasonCodes.Contains(IdentityAdjudication.ReasonCodes.EvidenceAgainstWithoutSupport);

    public bool RecordsDeathBeforeAccountOpening() => ReasonCodes.Contains(IdentityAdjudication.ReasonCodes.DeathBeforeAccountOpening);

    public bool IsLeftUndecidedByACommonName() => ReasonCodes.Contains(IdentityAdjudication.ReasonCodes.CommonNameNoDirectMatch);

    public bool DisagreesWithAttachedNews() => Evidence.Values.Any(EvidenceQuestions.DisagreesWithTheProfile);

    public void EnsurePossible()
    {
        if (Evidence is null || ReasonCodes is null || ReasonCodes.Any(string.IsNullOrEmpty) || !HoldsTogether(Basis())) throw Impossible();
    }

    private bool HoldsTogether(IdentityBasis basis) =>
        (basis is not (IdentityBasis.MatchByWeight or IdentityBasis.NoMatchByWeight) || MatchWeight is not null)
        && (!StrongWithoutConcludingRule || Decision == IdentityDecision.ProbableMatch);

    private bool FollowsTheRules(IdentityBasis basis) =>
        Basis() == basis
        && IdentityBases.RowFits(basis, Stage3Row, ReasonCodes[0])
        && (HardConflict is null || IdentityBases.GateFits(basis, HardConflict))
        && !(IsConcluded() && ReasonCodes.Contains(IdentityBases.Downgrade));

    private IdentityResult ConcludedByWeight(IdentityBasis rule, MatchWeight weight, int? row) => Basis() == IdentityBasis.Stage3
        ? (this with { ReasonCodes = [.. IdentityBases.ConcludingCodes(rule), .. ReasonCodes], Stage3Row = row, MatchWeight = weight, StrongWithoutConcludingRule = false }).On(rule)
        : throw Impossible();

    private IdentityResult On(IdentityBasis basis)
    {
        var concluded = this with { Decision = IdentityBases.Decision(basis, Stage3Row) };
        concluded.EnsurePossible();
        return concluded.FollowsTheRules(basis) ? concluded : throw concluded.Impossible();
    }

    private InvalidOperationException Impossible() =>
        new($"No identity rule concludes {Decision} on hard conflict {HardConflict ?? "none"}, stage 3 row {Stage3Row?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}, reasons {string.Join(",", ReasonCodes ?? [])}.");
}
