using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Integration.Cases;

// docs/domain/screening-and-sources.md#combination-matrix
[Integration(typeof(AssessmentPolicy))]
public class CombinationMatrixSweepTests
{
    [Fact]
    public void The_combination_matrix_is_the_same_for_every_list_type()
    {
        var space = (from type in Enum.GetValues<ListType>() from cell in CombinationMatrix.Table select (Type: type, Cell: cell)).ToList();
        var violation = space.Select(c => (c.Type, c.Cell, Actual: Result(c.Type, c.Cell.Condition, c.Cell.Identity)))
            .FirstOrDefault(x => x.Actual != x.Cell.Pair);
        Assert.True(violation == default,
            $"list type {violation.Type}, condition {violation.Cell.Condition}, identity {violation.Cell.Identity}: pair result {violation.Actual}, the matrix says {violation.Cell.Pair}");
        Assert.Equal(Enum.GetValues<ListType>().Length * CombinationMatrix.Table.Count, space.Count);
    }

    private static ScreeningAssessment Result(ListType type, ConditionStatus status, IdentityDecision decision)
    {
        var condition = new SourceCondition(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, "test", []);
        var identity = new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, null, decision, []);
        return AssessmentPolicy.Assess([condition], identity).Result;
    }
}
