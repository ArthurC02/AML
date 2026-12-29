using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PublicTextReading.Lookups;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(JudgmentLookup), typeof(NotCheckedWords))]
public class JudgmentLookupTests
{
    private static readonly LookupId Id = new("l-1");
    private static readonly LookupCoverage Covered = new(DateTimeOffset.UnixEpoch, new JudgmentCoverage(new(2026, 6, 1), new(2026, 12, 22), 0, ["M"], []));

    private static LookedUpJudgment Judgment(int number, bool pinned = true)
    {
        var id = JudgmentId.Parse($"TPDM,115,金訴,{number},20260615,1");
        return new(id, DocumentKeys.IdOf(id), pinned);
    }

    private static JudgmentLookup Looked(LookupCoverage? coverage, int leftOut, IReadOnlyList<LookedUpJudgment> judgments, params LookupIncompleteness[] causes) =>
        JudgmentLookup.Of(Id, null, causes) with { Coverage = coverage, LeftOut = leftOut, Judgments = judgments };

    [Fact]
    public void A_complete_lookup_says_what_was_compared_and_which_days_it_covers()
    {
        Assert.Equal("裁判書查詢完整；沒有載有同名者的裁判書；只含 2026-06-01 至 2026-12-22 已收集的刑事裁判書", NotCheckedWords.Said(Looked(Covered, 0, [])));
        Assert.Equal("裁判書查詢完整；已比對 2 份載有同名者的裁判書；另有 3 位同名者因所載年齡或出生日期相差三年以上而未比對；只含 2026-06-01 至 2026-12-22 已收集的刑事裁判書",
            NotCheckedWords.Said(Looked(Covered, 3, [Judgment(1), Judgment(2)])));
        Assert.Equal("裁判書查詢完整；查到的 3 位同名者都因所載年齡或出生日期相差三年以上而未比對；只含 2026-06-01 至 2026-12-22 已收集的刑事裁判書",
            NotCheckedWords.Said(Looked(Covered, 3, [])));
    }

    [Fact]
    public void The_kinds_the_courts_and_the_judgments_not_read_are_said_beside_the_days()
    {
        var lookup = Looked(Covered with { Judgments = Covered.Judgments! with { NotRead = 4, Kinds = ["V", "M", "A", "P", "C"], Courts = ["TPD", "KSD"] } }, 0, [],
            LookupIncompleteness.JudgmentsNotRead);

        Assert.Equal("裁判書查詢不完整，不得視為查無裁判書（有裁判書未能讀取）；只含 2026-06-01 至 2026-12-22 已收集的民事、刑事、行政、懲戒、憲法裁判書，法院限 TPD、KSD"
            + "（該期間收集的全部裁判書中有 4 份未能讀取，不知是否載有同名者）", NotCheckedWords.Said(lookup));
    }

    [Theory]
    [InlineData(LookupIncompleteness.JudgmentsNotCollected, "裁判書尚未收集")]
    [InlineData(LookupIncompleteness.IndexRowUnreadable, "索引有無法讀取的資料")]
    [InlineData(LookupIncompleteness.DocumentNotRead, "有文件目前沒有讀取結果")]
    public void An_incomplete_lookup_is_never_worded_as_nothing_found(LookupIncompleteness cause, string words)
    {
        var lookup = Looked(null, 0, [Judgment(1, pinned: false)], cause);

        Assert.False(lookup.Complete);
        Assert.Equal($"裁判書查詢不完整，不得視為查無裁判書（{words}）", NotCheckedWords.Said(lookup));
    }

    [Theory]
    [InlineData(JudgmentLookupGap.SubjectKindNotSupported, "受檢對象是法人，尚不支援查詢")]
    [InlineData(JudgmentLookupGap.NameNotSent, "有姓名寫法無法送出查詢")]
    public void A_lookup_not_asked_for_is_incomplete_and_says_why(JudgmentLookupGap gap, string words)
    {
        var lookup = JudgmentLookup.NotAsked(Id, gap);

        Assert.Equal((false, true), (lookup.Complete, lookup.IsBecause(gap)));
        Assert.Equal($"裁判書查詢不完整，不得視為查無裁判書（{words}）", NotCheckedWords.Said(lookup));
    }

    [Fact]
    public void Each_cause_is_listed_once_what_was_not_asked_for_first()
    {
        var lookup = JudgmentLookup.Of(Id, JudgmentLookupGap.NameNotSent,
            [LookupIncompleteness.DocumentNotRead, LookupIncompleteness.JudgmentsNotCollected, LookupIncompleteness.DocumentNotRead]);

        Assert.Equal(["NAME_NOT_SENT", "JUDGMENTS_NOT_COLLECTED", "DOCUMENT_NOT_READ"], lookup.Incomplete);
    }

    [Theory]
    [InlineData(true, "file", false, true)]
    [InlineData(true, null, true, false)]
    [InlineData(false, null, true, true)]
    [InlineData(false, null, false, false)]
    public void A_judgment_found_is_pinned_when_read_or_still_held_and_is_not_read_without_its_file(bool answered, string? file, bool held, bool pinned)
    {
        var judgment = Judgment(1, pinned);
        var read = answered ? new Dictionary<DocumentId, string?> { [judgment.DocumentId] = file } : [];

        var lookup = new JudgmentsRead([judgment.JudgmentId], read, held ? new HashSet<DocumentId> { judgment.DocumentId } : [])
            .Lookup(Id, JudgmentLookupGap.NameNotSent, [LookupIncompleteness.JudgmentsNotRead]);

        Assert.Equal([judgment], lookup.Judgments);
        Assert.Equal(file is null ? ["NAME_NOT_SENT", "DOCUMENT_NOT_READ", "JUDGMENTS_NOT_READ"] : ["NAME_NOT_SENT", "JUDGMENTS_NOT_READ"], lookup.Incomplete);
    }

    [Fact]
    public void Every_cause_the_platform_can_name_is_said_in_words()
    {
        Assert.All(Enum.GetValues<LookupIncompleteness>(), cause =>
            Assert.EndsWith($"（{CodeCatalog.Table.Find(cause)!.Name}）", NotCheckedWords.Said(Looked(null, 0, [], cause)), StringComparison.Ordinal));
    }

    [Fact]
    public void A_lookup_still_holds_after_another_unless_what_it_found_or_could_not_check_differs()
    {
        var held = Looked(Covered, 1, [Judgment(1)], LookupIncompleteness.IndexRowUnreadable);

        var days = Covered.Judgments! with { Kinds = ["M"], Courts = [] };
        Assert.True(held.StillHoldsAfter(held with { LookupId = new("l-2"), Coverage = new(DateTimeOffset.UnixEpoch.AddDays(1), days) }));
        Assert.False(held.StillHoldsAfter(held with { LeftOut = 2 }));
        Assert.True(held.StillHoldsAfter(held with { Coverage = Covered with { Judgments = days with { Through = new(2026, 12, 23) } } }));
        Assert.All([days with { Through = new(2026, 12, 21) }, days with { From = new(2026, 6, 2) }, days with { NotRead = 1 }, days with { Kinds = ["M", "V"] }, days with { Courts = ["TPD"] }, (JudgmentCoverage?)null],
            other => Assert.False(held.StillHoldsAfter(held with { Coverage = Covered with { Judgments = other } })));
        Assert.False(held.StillHoldsAfter(Looked(Covered, 1, [Judgment(1)])));
        Assert.False(held.StillHoldsAfter(held with { Judgments = [Judgment(1, pinned: false)] }));
        Assert.False(held.StillHoldsAfter(held with { Judgments = [Judgment(2)] }));
    }

    [Theory]
    [InlineData("裁判書查詢.json", true)]
    [InlineData(@"in\裁判書查詢.json", true)]
    [InlineData("裁判書_ab.json", false)]
    public void The_lookup_s_file_is_told_by_its_name(string name, bool file) => Assert.Equal(file, CaseFiles.JudgmentLookup.IsFile(name));
}
