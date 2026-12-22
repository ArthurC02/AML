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

    // docs/domain/screening-and-sources.md#leaning-of-a-review: in every cell of every list type the leaning is the table's (a row-2
    // PROBABLE_MATCH REVIEW toward MATCH, a noted REVIEW identity on adverse media toward NO_MATCH, nothing else), and a leaning's
    // reason changes neither the result nor the priority.
    [Fact]
    public void A_leaning_is_the_tables_and_never_changes_the_pair_result_or_priority()
    {
        string?[] notes = [null, ReasonCodes.EvidenceAgainstWithoutSupport];
        var space = (from type in Enum.GetValues<ListType>() from cell in CombinationMatrix.Table from note in notes select (Type: type, Cell: cell, Note: note)).ToList();
        var violation = space.Select(c => (c.Type, c.Cell, c.Note, Plain: Assess(c.Type, c.Cell.Condition, c.Cell.Identity, null),
                Noted: Assess(c.Type, c.Cell.Condition, c.Cell.Identity, c.Note)))
            .FirstOrDefault(x => (x.Noted.Result, x.Noted.Priority) != (x.Cell.Pair, x.Plain.Priority)
                || x.Noted.Leaning != ExpectedLeaning(x.Type, x.Cell.Pair, x.Cell.Identity, x.Note));
        Assert.True(violation == default,
            $"list type {violation.Type}, condition {violation.Cell.Condition}, identity {violation.Cell.Identity}, note {violation.Note}: "
            + $"{violation.Noted?.Result} {violation.Noted?.Priority} {violation.Noted?.Leaning}, the matrix says {violation.Cell.Pair} {violation.Plain?.Priority}");
        Assert.Equal(Enum.GetValues<ListType>().Length * CombinationMatrix.Table.Count * notes.Length, space.Count);
    }

    private static Leaning ExpectedLeaning(ListType type, ScreeningAssessment pair, IdentityDecision identity, string? note) =>
        pair != ScreeningAssessment.Review ? Leaning.None
        : identity == IdentityDecision.ProbableMatch ? Leaning.TowardMatch
        : identity == IdentityDecision.Review && note is not null && type == ListType.AdverseMedia ? Leaning.TowardNoMatch
        : Leaning.None;

    private static ScreeningAssessment Result(ListType type, ConditionStatus status, IdentityDecision decision) => Assess(type, status, decision, null).Result;

    private static PairAssessment Assess(ListType type, ConditionStatus status, IdentityDecision decision, string? note)
    {
        var condition = new SourceCondition(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, "test", []);
        // A PROBABLE_MATCH on an agreeing unique identifier (row 2), nothing against it.
        var row = decision == IdentityDecision.ProbableMatch ? Stage3Rows.UniqueIdentifier : (int?)null;
        var identity = new IdentityResult(new Dictionary<EvidenceGroup, Evidence>(), null, row, decision, note is null ? [] : [note])
        { StrongWithoutConcludingRule = decision == IdentityDecision.ProbableMatch };
        return AssessmentPolicy.Assess([condition], identity);
    }
}
