using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PageAssessments))]
public class PageAssessmentTests
{
    private sealed class Scripted(params PageAssessorAnswer?[] answers)
    {
        public List<string> Sent { get; } = [];

        public Task<PageAssessorAnswer?> Ask(string text)
        {
            Sent.Add(text);
            return Task.FromResult(answers[Math.Min(Sent.Count - 1, answers.Length - 1)]);
        }
    }

    private static Task<PageAssessment> Assess(string text, Scripted assessor) => PageAssessments.AssessAsync(text, assessor.Ask, "test:0123456789ab");

    private static PageAssessorAnswer A(PageCategory category, bool organised = false, params PageParty[] parties) => new(category, organised, parties);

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
        Assert.Equal(tier, PageAssessments.Tier(category, organised));

    [Theory]
    [InlineData(9000, new[] { 0, 9000 })]
    [InlineData(9001, new[] { 0, 6000, 5500, 3501 })]
    [InlineData(12000, new[] { 0, 6000, 5500, 6500 })]
    [InlineData(12001, new[] { 0, 6000, 5500, 6000, 11000, 1001 })]
    [InlineData(21509, new[] { 0, 6000, 5500, 6000, 11000, 6000, 16500, 5009 })]
    public async Task A_page_goes_whole_up_to_9000_characters_and_in_overlapping_pieces_beyond(int length, int[] startsAndLengths)
    {
        var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('一' + i % 500)));
        var assessor = new Scripted(A(PageCategory.None));

        var assessed = await Assess(text, assessor);

        var expected = startsAndLengths.Chunk(2).Select(p => text.Substring(p[0], p[1])).ToList();
        Assert.Equal(expected, assessor.Sent);
        Assert.Equal((PageAssessmentStatus.Assessed, (PageCategory?)PageCategory.None, (PageTier?)PageTier.NotNegative, "test:0123456789ab"),
            (assessed.Status, assessed.Category, assessed.Tier, assessed.Version));
    }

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

        var first = await Assess(text, new Scripted(A(lower, lowerOrganised), A(higher, higherOrganised)));
        var second = await Assess(text, new Scripted(A(higher, higherOrganised), A(lower, lowerOrganised)));

        Assert.Equal(((PageCategory?)higher, higherOrganised, (PageTier?)PageAssessments.Tier(higher, higherOrganised)), (first.Category, first.Organised, first.Tier));
        Assert.Equal((first.Category, first.Organised, first.Tier), (second.Category, second.Organised, second.Tier));
    }

    [Fact]
    public async Task Organised_is_false_outside_a_scam_claim() =>
        Assert.False((await Assess("某公司涉嫌吸金。", new Scripted(A(PageCategory.Crime, organised: true)))).Organised);

    [Fact]
    public async Task Parties_are_kept_in_order_distinct_written_in_the_text_ignoring_case_and_only_from_pieces_not_none()
    {
        var text = "張文華與Acme Bank涉嫌詐欺。" + new string('甲', 12000) + "陳小華投訴Acme Bank。";
        var assessor = new Scripted(
            A(PageCategory.Crime, false, new(" 張文華 ", PagePartyKind.Person), new("ACME BANK", PagePartyKind.Firm), new("李四", PagePartyKind.Person), new("  ", PagePartyKind.Person)),
            A(PageCategory.None, false, new PageParty("陳小華", PagePartyKind.Firm)),
            A(PageCategory.ProductComplaint, false, new("張文華", PagePartyKind.Person), new("張文華", PagePartyKind.Firm), new("陳小華", PagePartyKind.Person)));

        var assessed = await Assess(text, assessor);

        Assert.Equal(3, assessor.Sent.Count);
        Assert.Equal([new PageParty("張文華", PagePartyKind.Person), new PageParty("ACME BANK", PagePartyKind.Firm), new PageParty("張文華", PagePartyKind.Firm),
            new PageParty("陳小華", PagePartyKind.Person)], assessed.Parties);
    }

    [Fact]
    public async Task At_most_30_parties_are_kept_the_first_ones()
    {
        var names = Enumerable.Range(0, 31).Select(i => "名" + (char)('一' + i)).ToList();
        var assessed = await Assess(string.Join("、", names) + "涉嫌詐欺。",
            new Scripted(A(PageCategory.Crime, false, [.. names.Select(n => new PageParty(n, PagePartyKind.Person))])));

        Assert.Equal(names.Take(30), assessed.Parties.Select(p => p.Name));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task Any_piece_without_an_answer_makes_the_document_unanswered_with_nothing_partial_and_no_further_piece_asked(int missing)
    {
        PageAssessorAnswer?[] answers = [A(PageCategory.Crime, false, new PageParty("甲", PagePartyKind.Person)), A(PageCategory.Crime, false, new PageParty("甲", PagePartyKind.Person))];
        answers[missing] = null;
        var assessor = new Scripted(answers);

        var assessed = await Assess(new string('甲', 9001), assessor);

        Assert.Equal((PageAssessmentStatus.Unanswered, (PageCategory?)null, false, (PageTier?)null, "test:0123456789ab"),
            (assessed.Status, assessed.Category, assessed.Organised, assessed.Tier, assessed.Version));
        Assert.Empty(assessed.Parties);
        Assert.Equal(missing + 1, assessor.Sent.Count);
    }
}
