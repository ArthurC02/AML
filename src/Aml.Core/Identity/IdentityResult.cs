using System.ComponentModel;
using Aml.Core.Shared;

namespace Aml.Core.Identity;

public enum IdentityDecision { NoMatch, Review, ProbableMatch, Match }

public enum Assumption { Agree, Conflict }

/// <summary>
/// What the identity decision would be if one direct identifier became comparable on both sides: a stage 3 row, for a
/// conflicting full DOB or a different valid national ID the stage 1 rule where the gate would close it, for an agreeing document the direct document
/// match, or for an agreeing full DOB the direct name and birth match. It names the row or rule and code only, never the external
/// result, and holds every other piece of evidence fixed.
/// </summary>
public sealed record WouldChangeIf(
    [property: Description("假設的項目：DOCUMENT 或 DATE_OF_BIRTH")] EvidenceGroup Field,
    [property: Description("假設相符（AGREE）或衝突（CONFLICT）")] Assumption Assumption,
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

    [Description("比對權重（Fellegi-Sunter）：每個比對到的證據群組一項 log2(m/u)，總和不是機率；自然人受檢對象對人物記錄才有，其他為 null")]
    public MatchWeight? MatchWeight { get; init; }
}
