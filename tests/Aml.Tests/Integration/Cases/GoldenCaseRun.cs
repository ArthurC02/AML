using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Integration.Cases;

internal static class GoldenCaseRun
{
    public static (CaseInput Input, CaseAnalysis Analysis) Run(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        return (input, CaseAnalyzer.Analyze(input, TestDates.AsOf));
    }

    public static void AssertEvidence(IdentityResult r, EvidenceGroup g, ComparisonStatus expected) =>
        Assert.Equal(expected, r.Evidence[g].Status);

    public static void AssertHitByItsCategoryAlone(SourceCondition c)
    {
        Assert.Equal((ConditionStatus.Hit, ConditionBasis.CategoryMapping, null), (c.Status, c.Basis, c.StageReaders));
        Assert.Empty(c.ReasonCodes);
    }

    public static void AssertConsistentAtTheBirthYear(IdentityResult id)
    {
        Assert.Equal((Exact, (string?)null), (id.Evidence[EvidenceGroup.Name].Status, id.Evidence[EvidenceGroup.Name].Detail));
        AssertEvidence(id, EvidenceGroup.Gender, Exact);
        AssertEvidence(id, EvidenceGroup.Nationality, Exact);
        AssertEvidence(id, EvidenceGroup.DateOfBirth, Partial);
        Assert.Equal(Strength.Low, id.Evidence[EvidenceGroup.DateOfBirth].Strength);
        AssertEvidence(id, EvidenceGroup.Document, ProfileMissing);
        Assert.Equal(4, id.Stage3Row);
        Assert.Equal(IdentityDecision.ProbableMatch, id.Decision);
        Assert.Equal([ReasonCodes.ConsistentAtAvailablePrecision, ReasonCodes.NoBilateralDirectIdentifier], id.ReasonCodes);
    }
}
