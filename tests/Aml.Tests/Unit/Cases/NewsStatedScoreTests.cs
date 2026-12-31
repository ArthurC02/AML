using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ScoringRule))]
public class NewsStatedScoreTests
{
    private static NewsItem News(string text) => new("DOC1", "標題", "某報", null, text);

    private static readonly SourceProfile IdentificationProfile =
        new(ProfileKey.Of("WEB:P1-1"), null, ["張文華"], [], [], [], [], [], [], [], null, [], []);

    [Fact]
    public void A_document_birth_date_within_two_years_is_neutral_and_scores_nothing()
    {
        var r = IdentityDecisionPolicy.Decide(PairInputs.Customer(), IdentificationProfile, [News("張文華（男，民國70年1月1日生）涉嫌詐欺。")]);

        var e = r.Evidence[EvidenceGroup.StatedBirthDate];
        Assert.Equal((Direction.Neutral, Partial, Strength.None, ReasonCodes.StatedBirthDateWithinTolerance), (e.Direction, e.Status, e.Strength, e.Detail));
        Assert.Equal((6, ReasonCodes.NoNonPrerequisiteSupport), (r.Stage3Row, r.ReasonCodes[0]));
        Assert.All(ScoringRule.Identity(r, entityRecord: false, SourceKind.AllowlistedNews).Items, i => Assert.Equal(0m, i.Points));
        Assert.Equal(6, IdentityDecisionPolicy.Decide(PairInputs.Customer(), PairInputs.Listed(), [News("張文華（男，民國70年1月1日生）涉嫌詐欺。")]).Stage3Row);
    }
}
