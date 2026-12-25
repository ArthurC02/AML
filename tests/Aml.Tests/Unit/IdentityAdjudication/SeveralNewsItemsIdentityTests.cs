using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(NewsStatedCheck), typeof(EvidenceBuilder))]
public class SeveralNewsItemsIdentityTests
{
    private static readonly PartialDate Reported = new(2026, 5, 20);

    private static readonly ScreenedSubject Customer =
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static readonly SourceProfile Profile =
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text, PartialDate? on = null) => new(new("1"), null, "標題", "某報", on ?? Reported, text);

    [Fact]
    public void A_compatible_age_in_one_item_keeps_a_far_age_in_another_from_concluding()
    {
        var r = IdentityDecisionPolicy.Decide(Customer, Profile, [Item("張文華（46歲）涉嫌詐欺。"), Item("張文華（70歲）涉嫌詐欺。")]);

        var age = r.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal((Conflict, ReasonCodes.AgeDifferenceAtReport), (age.Status, age.Detail));
        Assert.Equal("報導年齡 46 歲；依報導日期 2026-05-20 推算 46 歲；報導年齡 70 歲；依報導日期 2026-05-20 推算 46 歲", age.Note);
        Assert.Null(r.HardConflict);
        Assert.Equal(IdentityDecision.Review, r.Decision);
    }

    [Fact]
    public void Far_ages_in_every_item_conclude_as_in_one()
    {
        var r = IdentityDecisionPolicy.Decide(Customer, Profile, [Item("張文華（70歲）涉嫌詐欺。"), Item("張文華（20歲）涉嫌詐欺。")]);
        Assert.Equal((ReasonCodes.StatedDobConflict, IdentityDecision.NoMatch), (r.HardConflict, r.Decision));
    }

    [Fact]
    public void An_item_whose_age_cannot_be_compared_neither_blocks_nor_concludes()
    {
        var undated = Item("張文華（46歲）涉嫌詐欺。") with { PublishedOn = null };
        var r = IdentityDecisionPolicy.Decide(Customer, Profile, [Item("張文華（70歲）涉嫌詐欺。"), undated]);
        Assert.Equal((Conflict, ReasonCodes.StatedDobConflict), (r.Evidence[EvidenceGroup.StatedAge].Status, r.HardConflict));
    }

    [Fact]
    public void A_near_birth_date_in_one_item_keeps_a_far_one_in_another_from_concluding()
    {
        NewsItem near = Item("張文華（男，民國70年1月1日生）涉嫌詐欺。"), far = Item("張文華（男，民國50年1月1日生）涉嫌詐欺。");

        var both = IdentityDecisionPolicy.Decide(Customer, Profile, [near, far]);
        var stated = both.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Conflict, ReasonCodes.NewsBirthDateDifference, "新聞所載出生日期 1981-01-01、1961-01-01；客戶出生日期 1980-05-20"), (stated.Status, stated.Detail, stated.Note));
        Assert.Equal((null, IdentityDecision.Review, 1), (both.HardConflict, both.Decision, both.Stage3Row));

        Assert.Equal(ReasonCodes.StatedDobConflict, IdentityDecisionPolicy.Decide(Customer, Profile, [far]).HardConflict);
    }

    [Fact]
    public void Genders_of_all_items_are_one_reading()
    {
        Assert.Equal(ReasonCodes.NewsGenderAgrees, NewsStatedCheck.CheckGender(Customer, Profile, [Item("張文華（男）涉嫌詐欺。"), Item("張文華涉嫌詐欺。")])!.Detail);
        Assert.Null(NewsStatedCheck.CheckGender(Customer, Profile, [Item("張文華（男）涉嫌詐欺。"), Item("張文華（女）涉嫌詐欺。")]));
    }

    [Fact]
    public void Every_report_date_is_an_event_of_the_temporal_check()
    {
        var e = EvidenceBuilder.TemporalEvidence(Customer, Profile, [Item("張文華涉嫌詐欺。", new PartialDate(2026, 5, 20)), Item("張文華涉嫌詐欺。", new PartialDate(1994, 1, 1))]);
        Assert.Equal("最早事件時最多 13 歲", e!.Note);
    }
}
