using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

public enum IdentityDecision { NoMatch, Review, ProbableMatch, Match }

public enum Assumption { Agree, Conflict }

/// <summary>The identity decision if one direct identifier became comparable on both sides, all other evidence fixed; never the external result.</summary>
public sealed record WouldChangeIf(
    [property: Description("假設的項目：DOCUMENT 或 DATE_OF_BIRTH")] EvidenceGroup Field,
    [property: Description("假設相符（AGREE）或不一致（CONFLICT）")] Assumption Assumption,
    [property: Description("假設成立時的第三階段列號；完整出生日期衝突與身分證字號不符是第一階段硬衝突、證件直接相符與姓名與出生日期直接相符（MATCH）不經第三階段，皆為 null")] int? Stage3Row,
    [property: Description("假設成立時的身分判斷（不是對外結果）")] IdentityDecision Decision,
    [property: Description("假設成立時的理由碼")] string ReasonCode,
    [property: Description("中文說明")] string Text);

public sealed record IdentityResult(
    [property: Description("各證據群組的比對結果")] IReadOnlyDictionary<EvidenceGroup, Evidence> Evidence,
    [property: Description("第一階段硬衝突代碼")] string? HardConflict,
    [property: Description("第三階段決策表列號（1～6）；直接證件相符、硬衝突或非自然人規則時可能為 null")] int? Stage3Row,
    [property: Description("身分判斷")] IdentityDecision Decision,
    [property: Description("身分判斷的理由碼，第一個是決定的理由")] IReadOnlyList<string> ReasonCodes)
{
    [Description("比對前視為缺漏的日期（不是真實日期，或晚於分析日）的 finding；沒有時為 null")]
    public IReadOnlyList<string>? Findings { get; init; }

    [Description("比對權重（Fellegi-Sunter）：每個比對到的證據群組一項權重（log2(m/u)，表示相符的層級最低為 0），總和不是機率；自然人受檢對象對人物記錄才有，其他為 null")]
    public MatchWeight? MatchWeight { get; init; }

    [Description("出生日期、證件、性別、國籍中，名單有可比對的值而受檢對象未提供或無法使用的項目；自然人受檢對象對人物記錄才有，沒有這樣的項目時為 null。只供說明，不影響判斷")]
    public IReadOnlyList<EvidenceGroup>? MissingKeyFields { get; init; }

    [Description("很可能是同一人（PROBABLE_MATCH），憑唯一識別碼或強力佐證（第三階段第 2、3 列），且沒有任何阻擋自動 MATCH 的反證（組織記錄：沒有矛盾的其他識別碼）；只有此時待審核傾向符合")]
    public bool StrongWithoutConcludingRule { get; init; }
}
