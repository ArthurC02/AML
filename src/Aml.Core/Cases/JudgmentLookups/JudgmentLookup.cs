using System.ComponentModel;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.JudgmentLookups;

/// <summary>What of the subject was not asked for; what the platform could not check is its own <see cref="LookupIncompleteness"/>.</summary>
public enum JudgmentLookupGap { SubjectKindNotSupported, NameNotSent }

public sealed record LookedUpJudgment(
    [property: Description("裁判書的識別碼（法院自己的 id）")] JudgmentId JudgmentId,
    [property: Description("裁判書在公開資料平台的文件編號")] PageId PageId,
    [property: Description("true：已固定為案件輸入（裁判書_<pageId>.json）並比對；false：目前沒有讀取結果，未比對")] bool Pinned);

/// <summary>What a Case's judgment lookup came to, kept with its input (external-sources.md#the-judgment-lookup-of-a-case): no
/// name, and what was not checked beside what was.</summary>
public sealed record JudgmentLookup(
    [property: Description("查詢編號")] LookupId LookupId,
    [property: Description("true：沒有任何缺漏原因；false 時不得視為查無裁判書")] bool Complete,
    [property: Description("缺漏原因：未送出查詢的部分（JUDGMENT_LOOKUP_GAP），其後為未能查到的部分（LOOKUP_INCOMPLETE；MORE_PAGES 為尚有案件未持有的裁判書，再查詢一次會接著取得），每項一次；完整時為空")] IReadOnlyList<string> Incomplete,
    [property: Description("姓名索引的讀取時間與裁判書的收集範圍；未送出查詢時省略")] LookupCoverage? Coverage,
    [property: Description("裁判書上的同名者中，因所載年齡或出生日期都與受檢對象的出生年相差三年以上而未列出的人數；查詢期間重新讀取的裁判書可能重複計入，故為上限")] int LeftOut,
    [property: Description("載有同名者的裁判書，依文件編號的順序")] IReadOnlyList<LookedUpJudgment> Judgments)
{
    public static JudgmentLookup Of(LookupId lookupId, JudgmentLookupGap? notAsked, IEnumerable<LookupIncompleteness> notChecked, LookupCoverage? coverage, int leftOut,
        IReadOnlyList<LookedUpJudgment> judgments)
    {
        List<string> each = [.. notAsked is { } gap ? [EnumCodes.Code(gap)] : (string[])[], .. notChecked.Distinct().Order().Select(EnumCodes.Code)];
        return new(lookupId, each.Count == 0, each, coverage, leftOut, judgments);
    }

    /// <summary>The run of a subject the platform is not asked about.</summary>
    public static JudgmentLookup NotAsked(LookupId lookupId, JudgmentLookupGap gap) => Of(lookupId, gap, [], null, 0, []);

    public bool IsBecause(JudgmentLookupGap gap) => Incomplete.Contains(EnumCodes.Code(gap));

    /// <summary>Whether what this says still holds after a later lookup; when that one read the index, and a later last day, is no difference.</summary>
    public bool StillHoldsAfter(JudgmentLookup later) =>
        LeftOut == later.LeftOut && Covers(later.Coverage?.Judgments, Coverage?.Judgments)
        && Incomplete.SequenceEqual(later.Incomplete) && Judgments.SequenceEqual(later.Judgments);

    // A record compares its lists by reference: they are compared by content, the rest as the record does.
    private static bool Covers(JudgmentCoverage? later, JudgmentCoverage? held) =>
        later is null || held is null ? later is null && held is null
        : later.Through >= held.Through && later with { Through = held.Through, Kinds = held.Kinds, Courts = held.Courts } == held
            && later.Kinds.SequenceEqual(held.Kinds) && later.Courts.SequenceEqual(held.Courts);
}

/// <summary>The Case input file of the latest lookup, never a client's upload.</summary>
public static class JudgmentLookupFile
{
    public const string FileName = "裁判書查詢.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);
}
