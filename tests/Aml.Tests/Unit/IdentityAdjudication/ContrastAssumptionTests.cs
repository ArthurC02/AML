using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// wouldChangeIf (identity-adjudication.md#contrastive-explanation): the date an agreeing full DOB is assumed to be where the
/// customer gives none to the day, a re-run that stays REVIEW without a row, and an entity subject's document assumption,
/// which no match weight decides. Invented person 張文華; the customer has no birth date unless a row gives one.
/// </summary>
[Unit(typeof(DecisionContrast), typeof(IdentityDecisionPolicy))]
public class ContrastAssumptionTests
{
    private static ScreenedSubject Customer(PartialDate? dob = null, string? partyType = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob, ["TW"], null, null, null, null, [], [], PartyType: partyType);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華", "Chang Wen-hua"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static WouldChangeIf Only(EvidenceGroup field, Assumption assumption, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news,
        FellegiSunterParameters? set = null)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, news, rules: new(matchWeight: set));
        Assert.Equal(Stage3Rows.NoSupport, r.Stage3Row);
        return Assert.Single(DecisionContrast.Of(r, s, p, news, rules: new(matchWeight: set)), c => c.Field == field && c.Assumption == assumption);
    }

    // The Profile's one full date goes to the customer, who is then 13 at the start of the Profile's role on 1994-05-10 (14
    // if born on the first of the month): the stage 1 conflict, held at REVIEW without a row by the source-quality
    // downgrade, as the Profile's own date makes the role date suspect.
    [Fact]
    public void The_Profile_s_one_full_date_is_assumed_to_the_day()
    {
        var p = Profile(new PartialDate(1980, 5, 20)) with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(1994, 5, 10))] };
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Customer(), p, []);
        Assert.Equal(((int?)null, IdentityDecision.Review, ReasonCodes.ImpossibleAgeAtReportedEvent), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    // The Profile's year only: both sides take 1990-01-01, so the age a news item states on 2005-06-01, 15, agrees and the
    // pair is row 4; under 1970-01-01 it would differ (row 1, AGE_DIFFERENCE_AT_REPORT).
    [Fact]
    public void A_Profile_year_alone_is_assumed_as_its_first_day()
    {
        List<NewsItem> news = [new(new("1"), "DOC1", "標題", "某報", new PartialDate(2005, 6, 1), "張文華（15歲）涉嫌詐欺。")];
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Customer(), Profile(new PartialDate(1990)), news);
        Assert.Equal((4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    // Neither side gives a date, so any real one is assumed: under it the customer would be five at the Profile role's start,
    // the stage 1 conflict, which the Profile's own assumed date makes a source-quality downgrade: REVIEW without a row.
    [Fact]
    public void A_re_run_that_stays_review_without_a_row_is_listed_as_review()
    {
        var p = Profile() with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(1975, 1, 5))] };
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, Customer(), p, []);
        Assert.Equal((null, IdentityDecision.Review, ReasonCodes.ImpossibleAgeAtReportedEvent, $"若完整出生日期相符：仍需覆核 {ReasonCodes.ImpossibleAgeAtReportedEvent}"),
            (agree.Stage3Row, agree.Decision, agree.ReasonCode, agree.Text));
    }

    // A date with no year (a default value from a direct caller) is no real date: as with none, any real date is assumed on
    // both sides, which agree, so the pair would be row 4.
    [Theory]
    [InlineData("customer")]
    [InlineData("Profile")]
    public void An_unreal_supplied_date_is_assumed_as_any_real_date(string side)
    {
        var (s, p) = side == "customer" ? (Customer(default(PartialDate)), Profile()) : (Customer(), Profile(default(PartialDate)));
        var agree = Only(EvidenceGroup.DateOfBirth, Assumption.Agree, s, p, []);
        Assert.Equal((4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    // An entity subject carries no match weight (identity-rules.md#match-weight), so an agreeing document is row 2 even under a
    // set whose MATCH threshold the document and the name alone reach.
    [Fact]
    public void An_entity_subjects_agreeing_document_is_row_2_whatever_the_weight_would_say()
    {
        var set = FellegiSunterParameters.Default with { Version = "fs-test-entity", MatchAtOrAbove = 1 };
        var agree = Only(EvidenceGroup.Document, Assumption.Agree, Customer(partyType: "公司"), Profile(), [], set);
        Assert.Equal((Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }
}
