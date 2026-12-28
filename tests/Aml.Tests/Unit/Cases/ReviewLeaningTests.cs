using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Tests.Unit.Cases.LeaningPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(AssessmentPolicy))]
public class ReviewLeaningTests
{
    public enum Note { None, AgainstWithoutSupport }

    private static IdentityResult Identity(IdentityDecision decision, Note note) =>
        new(new Dictionary<EvidenceGroup, Evidence>(), null, decision == IdentityDecision.ProbableMatch ? 2 : 6, decision, note == Note.AgainstWithoutSupport
            ? [ReasonCodes.NoNonPrerequisiteSupport, ReasonCodes.EvidenceAgainstWithoutSupport]
            : [ReasonCodes.NoNonPrerequisiteSupport])
        { StrongWithoutConcludingRule = decision == IdentityDecision.ProbableMatch };

    private static SourceCondition Condition(ListType type, ConditionStatus status) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, []);

    [Theory]
    [InlineData("row 2", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("row 2, dead before the opening", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("row 3", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("row 3, dead before the opening", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("row 3, the customer's ID only among the record's other identifiers", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.StrongSupport)]
    [InlineData("row 4", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.ConsistentAtPrecision)]
    [InlineData("row 2, calendar-pattern birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, notes state a far birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another birth date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another gender", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, news states another age", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, native name differs", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, model-read record", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, an unparseable field", IdentityDecision.ProbableMatch, "符合（待審核）", Stage3Rows.UniqueIdentifier)]
    [InlineData("row 2, scattered birth dates, one agrees", IdentityDecision.ProbableMatch, "符合（待審核）", Stage3Rows.UniqueIdentifier)]
    [InlineData("sole proprietor, death flag contradicts the date", IdentityDecision.ProbableMatch, "待審核", Stage3Rows.UniqueIdentifier)]
    [InlineData("sole proprietor", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("sole proprietor, notes cut", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("sole proprietor, notes unread", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, generic label", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, failing check", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, Hong Kong", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, names differ", IdentityDecision.ProbableMatch, "符合（待審核）")]
    [InlineData("entity, IMO equal, registrations differ", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, registration equal, IMOs differ", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a second registration on the record", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a second registration on the subject", IdentityDecision.ProbableMatch, "待審核")]
    [InlineData("entity, a country beside an unread value in one cell", IdentityDecision.Review, "待審核")]
    [InlineData("entity, the same with the reader's finding", IdentityDecision.Review, "待審核")]
    public void A_PROBABLE_MATCH_leans_toward_MATCH_on_strong_evidence_with_nothing_against(string input, IdentityDecision decision, string label, int? row = null)
    {
        var (s, p) = Pair(input);
        var identity = IdentityDecisionPolicy.Decide(s, p, NewsOf(input));
        Assert.Equal(decision, identity.Decision);
        if (row is not null) Assert.Equal(row, identity.Stage3Row);
        foreach (var status in new[] { ConditionStatus.Hit, ConditionStatus.Unknown })
        {
            var pair = AssessmentPolicy.Assess([Condition(ListType.Pep, status)], identity);
            Assert.Equal(label, ResultLabels.Of(pair.Result, pair.Leaning));
            Assert.Equal(label == "符合（待審核）", pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansMatch));
        }
        var notHit = AssessmentPolicy.Assess([Condition(ListType.Pep, ConditionStatus.NotHit)], identity);
        Assert.Equal((ScreeningAssessment.NotApplicable, Leaning.None), (notHit.Result, notHit.Leaning));
    }

    [Theory]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.TowardNoMatch)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.NotHit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.TowardNoMatch)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Sanction }, new[] { ConditionStatus.Hit, ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia, ListType.Pep }, new[] { ConditionStatus.Hit, ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.Review, Note.None, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None)]
    [InlineData(IdentityDecision.ProbableMatch, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Sanction }, new[] { ConditionStatus.Hit }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch)]
    [InlineData(IdentityDecision.ProbableMatch, Note.None, new[] { ListType.Pep }, new[] { ConditionStatus.NotHit }, ScreeningAssessment.NotApplicable, null, Leaning.None)]
    [InlineData(IdentityDecision.Match, Note.AgainstWithoutSupport, new[] { ListType.AdverseMedia }, new[] { ConditionStatus.Unknown }, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None)]
    public void A_REVIEW_leans_only_where_its_rule_holds(IdentityDecision decision, Note note, ListType[] types, ConditionStatus[] statuses,
        ScreeningAssessment result, ReviewPriority? priority, Leaning leaning)
    {
        Assert.Equal(types.Length, statuses.Length);
        var pair = AssessmentPolicy.Assess([.. types.Zip(statuses, Condition)], Identity(decision, note));

        Assert.Equal((result, priority, leaning), (pair.Result, pair.Priority, pair.Leaning));
        Assert.Equal((leaning == Leaning.TowardNoMatch, leaning == Leaning.TowardMatch),
            (pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansNoMatch), pair.ReasonCodes.Contains(AssessmentPolicy.ReviewLeansMatch)));
    }
}
