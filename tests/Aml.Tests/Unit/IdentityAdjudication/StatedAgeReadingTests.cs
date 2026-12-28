using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(StatedAgeCheck))]
public class StatedAgeReadingTests
{
    private static readonly PartialDate On = new(2026, 5, 20);

    [Fact]
    public void One_item_read_incompletely_keeps_a_far_age_of_another_item_from_concluding()
    {
        var far = News("張文華（30歲）涉嫌詐欺。", On);
        var cut = News(string.Concat(Enumerable.Repeat("張文華涉嫌詐欺。", 201)), On) with { ItemId = "DOC2" };
        Assert.False(NewsStated.Read(cut.Text, ["張文華"]).ReadsCompletely);
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(), [far, cut]);
        Assert.Equal((null, 1, Review), (r.HardConflict, r.Stage3Row, r.Decision));
        var alone = IdentityDecisionPolicy.Decide(Customer(), Listed(), [far]);
        Assert.Equal((StatedDobConflict, NoMatch), (alone.HardConflict, alone.Decision));
    }

    [Fact]
    public void A_far_age_of_a_profile_with_more_latin_aliases_than_searched_never_concludes()
    {
        var p = Listed(["張文華", .. Enumerable.Range(1, 100).Select(i => $"Alias Number{i}")]);
        var news = News("張文華（30歲）涉嫌詐欺。", On);
        var r = IdentityDecisionPolicy.Decide(Customer(), p, news);
        Assert.Equal((null, 1, AgeDifferenceAtReport), (r.HardConflict, r.Stage3Row, r.Evidence[EvidenceGroup.StatedAge].Detail));
        Assert.False(StatedAgeCheck.Concludes(Customer(), p, PairTexts.Items(new(Customer(), p, [news]))));
    }

    [Theory]
    [InlineData("張文華（1歲）涉嫌詐欺。", AgeDifferenceAtReport)]
    [InlineData("張文華（120歲）涉嫌詐欺。", AgeDifferenceAtReport)]
    [InlineData("張文華（0歲）涉嫌詐欺。", null, "UNPARSEABLE:statedAge")]
    [InlineData("張文華（200歲）涉嫌詐欺。", null, "UNPARSEABLE:statedAge")]
    [InlineData("被告張文華(1)涉嫌詐欺遭起訴。", null)]
    public void An_age_is_read_with_its_unit_and_from_1_to_120(string text, string? detail, string? finding = null)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(), News(text));
        Assert.Equal((detail, finding), (r.Evidence.GetValueOrDefault(EvidenceGroup.StatedAge)?.Detail, r.Findings?.Single()));
        if (detail is null) Assert.Equal((null, Review, Stage3Rows.NoSupport), (r.HardConflict, r.Decision, r.Stage3Row));
        var born = IdentityDecisionPolicy.Decide(Customer(), ListedBorn(Born), News(text));
        Assert.Equal((detail, finding), (born.Evidence.GetValueOrDefault(EvidenceGroup.StatedAge)?.Detail, born.Findings?.Single()));
    }

    [Fact]
    public void An_age_at_the_event_is_read_and_gives_no_age_difference()
    {
        const string text = "張文華時年30歲時涉嫌詐欺。";
        Assert.Equal(30, StatedAges.FindStatedAge(text, ["張文華"]));
        Assert.DoesNotContain(AgeDifferenceAtReport, IdentityDecisionPolicy.Decide(Customer(), Listed(), News(text)).ReasonCodes);
    }

    [Fact]
    public void An_empty_name_form_finds_no_age()
    {
        Assert.Null(StatedAges.FindStatedAge("某人45歲", ["", "張文華"]));
        Assert.Null(StatedAgeCheck.Check(Customer(), PairTexts.Items(new(Customer(), Listed("", "張文華"), [News("某人45歲")]))));
    }

    [Fact]
    public void An_age_reaching_before_year_1_is_never_a_conflict()
    {
        var customer = Customer() with { DateOfBirth = new PartialDate(10, 1, 1) };
        var e = StatedAgeCheck.Check(customer, PairTexts.Items(new(customer, Listed(), [News("張文華（44歲）涉嫌詐欺。", new PartialDate(45, 3, 1))])));
        Assert.Equal((AgeCompatibleAtReport, Direction.Neutral), (e?.Detail, e?.Direction));
    }

    [Fact]
    public void A_supplied_count_of_unreadable_ages_below_zero_gives_no_finding_and_no_exception()
    {
        IReadOnlyList<ReadItem> items = [new(1, News("張文華涉嫌詐欺。"), "DOC1", new NewsStated([], true, [], -1, [], [], null))];
        Assert.Null(StatedAgeCheck.Check(Customer(), items));
        Assert.Empty(StatedAgeCheck.InvalidAges(items));
    }
}
