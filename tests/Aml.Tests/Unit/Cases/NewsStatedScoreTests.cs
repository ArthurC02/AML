using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A birth date a received page states (identity-adjudication.md#birth-date-and-gender-stated-in-a-source) in the evidence
/// score. The check itself: Unit/IdentityAdjudication/NewsStatedCheckTests. The customer is a man born 1980-05-20.
/// </summary>
[Unit(typeof(ScoringRule))]
public class NewsStatedScoreTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Subject(PartialDate? dob, Gender? gender = Gender.Male, string? reference = null) =>
        new(SubjectRole.Customer, null, ["張文華"], gender, dob, ["TW"], null, reference, null, null, [], []);

    private static SourceProfile Profile(Gender? gender = Gender.Male, params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), gender, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem News(string text) => new(new("1"), "DOC1", "標題", "某報", null, text);

    // A person read from a received page, as PageCandidates.Profile maps it: names only.
    private static readonly SourceProfile PageProfile =
        new(ProfileKey.Of("WEB:P1-1"), null, ["張文華"], [], [], [], [], [], [], [], null, [], []);

    [Fact]
    public void A_page_birth_date_within_two_years_is_neutral_and_scores_nothing()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(Born), PageProfile, News("張文華（男，民國70年1月1日生）涉嫌詐欺。"));

        var e = r.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Neutral, Partial, Strength.None, ReasonCodes.PageBirthDateWithinTolerance), (e.Direction, e.Status, e.Strength, e.Detail));
        Assert.Equal((6, ReasonCodes.NoNonPrerequisiteSupport), (r.Stage3Row, r.ReasonCodes[0]));
        Assert.All(ScoringRule.Identity(r, entityRecord: false, record: SourceKind.AllowlistedNews, text: SourceKind.AllowlistedNews).Items, i => Assert.Equal(0m, i.Points));
        // The same text attached to a list Profile keeps its difference (row 1).
        Assert.Equal(1, IdentityDecisionPolicy.Decide(Subject(Born), Profile(), News("張文華（男，民國70年1月1日生）涉嫌詐欺。")).Stage3Row);
    }
}
