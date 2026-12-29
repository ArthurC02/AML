using System.ComponentModel;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.JudgmentLookups;

public enum JudgmentLookupGap { SubjectKindNotSupported, NameNotSent, PlatformNotAnswering }

public sealed record LookedUpJudgment(
    [property: Description("裁判書的識別碼（法院自己的 id）")] JudgmentId JudgmentId,
    [property: Description("裁判書在公開資料平台的文件編號")] DocumentId DocumentId,
    [property: Description("true：已固定為案件輸入（裁判書_<documentId>.json）並比對；false：目前沒有讀取結果，未比對")] bool Pinned);

public sealed record JudgmentsRead(IReadOnlyList<JudgmentId> Found, IReadOnlyDictionary<DocumentId, string?> Read, IReadOnlySet<DocumentId> Held)
{
    public JudgmentLookup Lookup(LookupId lookupId, JudgmentLookupGap? notAsked, IEnumerable<LookupIncompleteness> notChecked)
    {
        List<LookedUpJudgment> judgments = [.. Found.Select(id => (Id: id, Page: DocumentKeys.IdOf(id)))
            .Select(j => new LookedUpJudgment(j.Id, j.Page, Read.TryGetValue(j.Page, out var file) ? file is not null : Held.Contains(j.Page)))];
        var notRead = judgments.Exists(j => Read.GetValueOrDefault(j.DocumentId) is null);
        return JudgmentLookup.Of(lookupId, notAsked, notRead ? notChecked.Append(LookupIncompleteness.DocumentNotRead) : notChecked) with { Judgments = judgments };
    }
}

public sealed record JudgmentLookup(
    [property: Description("查詢編號")] LookupId LookupId,
    [property: Description("true：沒有任何缺漏原因；false 時不得視為查無裁判書")] bool Complete,
    [property: Description("缺漏原因：未送出查詢的部分（JUDGMENT_LOOKUP_GAP），其後為未能查到的部分（LOOKUP_INCOMPLETE；MORE_PAGES 為尚有案件未持有的裁判書，再查詢一次會接著取得），每項一次；完整時為空")] IReadOnlyList<string> Incomplete,
    [property: Description("姓名索引的讀取時間與裁判書的收集範圍；未送出查詢時省略")] LookupCoverage? Coverage,
    [property: Description("裁判書上的同名者中，因所載年齡或出生日期都與受檢對象的出生年相差三年以上而未列出的人數；查詢期間重新讀取的裁判書可能重複計入，故為上限")] int LeftOut,
    [property: Description("載有同名者的裁判書，依文件編號的順序")] IReadOnlyList<LookedUpJudgment> Judgments)
{
    public static JudgmentLookup Of(LookupId lookupId, JudgmentLookupGap? notAsked, IEnumerable<LookupIncompleteness> notChecked)
    {
        List<string> each = [.. notAsked is { } gap ? [EnumCodes.Code(gap)] : (string[])[], .. notChecked.Distinct().Order().Select(EnumCodes.Code)];
        return new(lookupId, each.Count == 0, each, null, 0, []);
    }

    public static JudgmentLookup NotAsked(LookupId lookupId, JudgmentLookupGap gap) => Of(lookupId, gap, []);

    public bool IsBecause(JudgmentLookupGap gap) => Incomplete.Contains(EnumCodes.Code(gap));

    public bool MayFindMore() => IsBecause(JudgmentLookupGap.PlatformNotAnswering) || Incomplete.Intersect(ReadLater.Select(EnumCodes.Code)).Any();

    private static readonly LookupIncompleteness[] ReadLater = [LookupIncompleteness.MorePages, LookupIncompleteness.DocumentNotRead, LookupIncompleteness.JudgmentsNotRead];

    public bool StillHoldsAfter(JudgmentLookup later) =>
        LeftOut == later.LeftOut && Covers(later.Coverage?.Judgments, Coverage?.Judgments)
        && Incomplete.SequenceEqual(later.Incomplete) && Judgments.SequenceEqual(later.Judgments);

    private static bool Covers(JudgmentCoverage? later, JudgmentCoverage? held) =>
        later is null || held is null ? later is null && held is null
        : later.Through >= held.Through && later with { Through = held.Through, Kinds = held.Kinds, Courts = held.Courts } == held
            && later.Kinds.SequenceEqual(held.Kinds) && later.Courts.SequenceEqual(held.Courts);
}
