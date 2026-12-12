using Aml.Core.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The page judgment's fixed rules (external-sources.md#page-judgment): the tier table, the pieces a long page is
/// sent in, how the pieces' answers combine, the parties kept, and a missing answer.</summary>
[Unit(typeof(PageJudgments))]
public class PageJudgmentTests
{
    /// <summary>Answers each piece in turn from the list given (the last repeated), and keeps the pieces as asked.</summary>
    private sealed class Scripted(params PageJudgeAnswer?[] answers)
    {
        public List<string> Sent { get; } = [];

        public Task<PageJudgeAnswer?> Ask(string text)
        {
            Sent.Add(text);
            return Task.FromResult(answers[Math.Min(Sent.Count - 1, answers.Length - 1)]);
        }
    }

    private static Task<PageJudgment> Judge(string text, Scripted judge) => PageJudgments.JudgeAsync(text, judge.Ask, "test:0123456789ab");

    private static PageJudgeAnswer A(PageCategory category, bool organised = false, params PageParty[] parties) => new(category, organised, parties);

    [Theory]
    [InlineData(PageCategory.Crime, false, PageTier.Key)]
    [InlineData(PageCategory.Crime, true, PageTier.Key)]
    [InlineData(PageCategory.Regulatory, false, PageTier.Key)]
    [InlineData(PageCategory.Regulatory, true, PageTier.Key)]
    [InlineData(PageCategory.ScamClaim, false, PageTier.Reference)]
    [InlineData(PageCategory.ScamClaim, true, PageTier.Key)]
    [InlineData(PageCategory.Civil, false, PageTier.Reference)]
    [InlineData(PageCategory.Civil, true, PageTier.Reference)]
    [InlineData(PageCategory.OtherCrime, false, PageTier.Reference)]
    [InlineData(PageCategory.OtherCrime, true, PageTier.Reference)]
    [InlineData(PageCategory.ProductComplaint, false, PageTier.Counted)]
    [InlineData(PageCategory.ProductComplaint, true, PageTier.Counted)]
    [InlineData(PageCategory.None, false, PageTier.NotNegative)]
    [InlineData(PageCategory.None, true, PageTier.NotNegative)]
    public void The_tier_follows_the_category_and_organised_by_the_table(PageCategory category, bool organised, PageTier tier) =>
        Assert.Equal(tier, PageJudgments.Tier(category, organised));

    [Theory]
    [InlineData(9000, new[] { 0, 9000 })]
    [InlineData(9001, new[] { 0, 6000, 5500, 3501 })]
    [InlineData(11500, new[] { 0, 6000, 5500, 6000 })]
    [InlineData(11501, new[] { 0, 6000, 5500, 6001 })]
    [InlineData(12000, new[] { 0, 6000, 5500, 6500 })]
    [InlineData(12001, new[] { 0, 6000, 5500, 6000, 11000, 1001 })]
    [InlineData(21509, new[] { 0, 6000, 5500, 6000, 11000, 6000, 16500, 5009 })]
    public async Task A_page_goes_whole_up_to_9000_characters_and_in_overlapping_pieces_beyond(int length, int[] startsAndLengths)
    {
        var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('一' + i % 500)));
        var judge = new Scripted(A(PageCategory.None));

        var judged = await Judge(text, judge);

        var expected = startsAndLengths.Chunk(2).Select(p => text.Substring(p[0], p[1])).ToList();
        Assert.Equal(expected, judge.Sent);
        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.None, (PageTier?)PageTier.NotNegative, "test:0123456789ab"),
            (judged.Status, judged.Category, judged.Tier, judged.Version));
    }

    // The order is CRIME, REGULATORY, organised SCAM_CLAIM, SCAM_CLAIM, CIVIL, OTHER_CRIME, PRODUCT_COMPLAINT, NONE: the higher
    // of two pieces wins whichever comes first.
    [Theory]
    [InlineData(PageCategory.Crime, false, PageCategory.Regulatory, false)]
    [InlineData(PageCategory.Regulatory, false, PageCategory.ScamClaim, true)]
    [InlineData(PageCategory.ScamClaim, true, PageCategory.ScamClaim, false)]
    [InlineData(PageCategory.ScamClaim, false, PageCategory.Civil, false)]
    [InlineData(PageCategory.Civil, false, PageCategory.OtherCrime, false)]
    [InlineData(PageCategory.OtherCrime, false, PageCategory.ProductComplaint, false)]
    [InlineData(PageCategory.ProductComplaint, false, PageCategory.None, false)]
    public async Task The_page_takes_the_highest_category_any_piece_gave(PageCategory higher, bool higherOrganised, PageCategory lower, bool lowerOrganised)
    {
        var text = new string('甲', 9001);

        var first = await Judge(text, new Scripted(A(lower, lowerOrganised), A(higher, higherOrganised)));
        var second = await Judge(text, new Scripted(A(higher, higherOrganised), A(lower, lowerOrganised)));

        Assert.Equal(((PageCategory?)higher, higherOrganised, (PageTier?)PageJudgments.Tier(higher, higherOrganised)), (first.Category, first.Organised, first.Tier));
        Assert.Equal((first.Category, first.Organised, first.Tier), (second.Category, second.Organised, second.Tier));
    }

    [Theory]
    [InlineData(PageCategory.Crime)]
    [InlineData(PageCategory.Civil)]
    [InlineData(PageCategory.None)]
    public async Task Organised_is_false_outside_a_scam_claim(PageCategory category)
    {
        var judged = await Judge("某公司涉嫌吸金。", new Scripted(A(category, organised: true)));

        Assert.False(judged.Organised);
        Assert.Equal(PageJudgments.Tier(category, false), judged.Tier);
    }

    [Fact]
    public async Task Parties_are_kept_in_order_distinct_written_in_the_text_ignoring_case_and_only_from_pieces_not_none()
    {
        var text = "張文華與Acme Bank涉嫌詐欺。" + new string('甲', 12000) + "陳小華投訴Acme Bank。";
        var judge = new Scripted(
            A(PageCategory.Crime, false, new(" 張文華 ", PagePartyKind.Person), new("ACME BANK", PagePartyKind.Firm), new("李四", PagePartyKind.Person), new("  ", PagePartyKind.Person)),
            A(PageCategory.None, false, new PageParty("陳小華", PagePartyKind.Firm)),
            A(PageCategory.ProductComplaint, false, new("張文華", PagePartyKind.Person), new("張文華", PagePartyKind.Firm), new("陳小華", PagePartyKind.Person)));

        var judged = await Judge(text, judge);

        Assert.Equal(3, judge.Sent.Count);
        Assert.Equal([new PageParty("張文華", PagePartyKind.Person), new PageParty("ACME BANK", PagePartyKind.Firm), new PageParty("張文華", PagePartyKind.Firm),
            new PageParty("陳小華", PagePartyKind.Person)], judged.Parties);
    }

    [Fact]
    public async Task At_most_30_parties_are_kept_the_first_ones()
    {
        var names = Enumerable.Range(0, 31).Select(i => "名" + (char)('一' + i)).ToList();
        var judged = await Judge(string.Join("、", names) + "涉嫌詐欺。",
            new Scripted(A(PageCategory.Crime, false, [.. names.Select(n => new PageParty(n, PagePartyKind.Person))])));

        Assert.Equal(names.Take(30), judged.Parties.Select(p => p.Name));
    }

    [Fact]
    public async Task A_page_judged_none_has_no_parties()
    {
        var judged = await Judge("張文華今天去爬山。", new Scripted(A(PageCategory.None, false, new PageParty("張文華", PagePartyKind.Person))));

        Assert.Equal((PageJudgmentStatus.Judged, (PageCategory?)PageCategory.None), (judged.Status, judged.Category));
        Assert.Empty(judged.Parties);
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(9001, 1)]
    [InlineData(9001, 0)]
    public async Task Any_piece_without_an_answer_makes_the_page_unanswered_with_nothing_partial_and_no_further_piece_asked(int length, int missing)
    {
        PageJudgeAnswer?[] answers = [A(PageCategory.Crime, false, new PageParty("甲", PagePartyKind.Person)), A(PageCategory.Crime, false, new PageParty("甲", PagePartyKind.Person))];
        answers[missing] = null;
        var judge = new Scripted(answers);

        var judged = await Judge(new string('甲', length), judge);

        Assert.Equal((PageJudgmentStatus.Unanswered, (PageCategory?)null, false, (PageTier?)null, "test:0123456789ab"),
            (judged.Status, judged.Category, judged.Organised, judged.Tier, judged.Version));
        Assert.Empty(judged.Parties);
        Assert.Equal(missing + 1, judge.Sent.Count);
    }
}
