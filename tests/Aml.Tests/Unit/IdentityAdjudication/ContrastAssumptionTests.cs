using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DecisionContrast), typeof(IdentityDecisionPolicy), Rule = "case-and-explanation.md#what-would-change-the-decision")]
public class ContrastAssumptionTests
{
    private static readonly ScreenedSubject Undated = PairInputs.Customer() with { DateOfBirth = null };

    private static SourceProfile Profile(params PartialDate[] dobs) => PairInputs.Listed("張文華", "Chang Wen-hua") with { DatesOfBirth = dobs };

    private static WouldChangeIf Only(EvidenceGroup field, Assumption assumption, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news,
        FellegiSunterParameters? set = null)
    {
        var rules = IdentityRules.Weighing(set ?? FellegiSunterParameters.Default);
        var r = IdentityDecisionPolicy.Decide(s, p, news, rules: rules);
        Assert.Equal(Stage3Rows.NoSupport, r.Stage3Row);
        return Assert.Single(DecisionContrast.Of(r, new(s, p, news, TestDates.AsOf), rules), c => c.Field == field && c.Assumption == assumption);
    }

    [Fact]
    public void The_Profile_s_one_full_date_is_assumed_to_the_day()
    {
        var p = Profile(new PartialDate(1980, 5, 20)) with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(1994, 5, 10))] };
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Undated, p, []);
        Assert.Equal(((int?)null, IdentityDecision.Review, ReasonCodes.ImpossibleAgeAtReportedEvent), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    [Fact]
    public void A_Profile_year_alone_is_assumed_as_its_first_day()
    {
        var news = PairInputs.News("張文華（15歲）涉嫌詐欺。", new(2005, 6, 1));
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Undated, Profile(new PartialDate(1990)), [news]);
        Assert.Equal((4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    [Fact]
    public void A_re_run_that_stays_review_without_a_row_is_listed_as_review()
    {
        var p = Profile() with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(1975, 1, 5))] };
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Undated, p, []);
        Assert.Equal((null, IdentityDecision.Review, ReasonCodes.ImpossibleAgeAtReportedEvent, $"若完整出生日期相符：仍需覆核 {ReasonCodes.ImpossibleAgeAtReportedEvent}"),
            (agree.Stage3Row, agree.Decision, agree.ReasonCode, agree.Text));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("Profile")]
    public void An_unreal_supplied_date_is_assumed_as_any_real_date(string side)
    {
        var (s, p) = side == "customer" ? (Undated with { DateOfBirth = default(PartialDate) }, Profile()) : (Undated, Profile(default(PartialDate)));
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, s, p, []);
        Assert.Equal((4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    [Fact]
    public void An_entity_subjects_agreeing_document_is_row_2_whatever_the_weight_would_say()
    {
        var set = FellegiSunterParameters.Default with { Version = "fs-test-entity", MatchAtOrAbove = 1 };
        var agree = Only(EvidenceGroup.IdentityDocument, Assumption.Agree, Undated with { PartyType = "公司" }, Profile(), [], set);
        Assert.Equal((Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }
}
