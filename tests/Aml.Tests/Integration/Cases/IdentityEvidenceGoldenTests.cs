using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer), typeof(TxtCaseReader))]
public class IdentityEvidenceGoldenTests
{
    [Fact]
    public void Occupation_without_employer_is_not_comparable_and_keeps_gc_11_at_row_4()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11"));
        var alert = CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts[0];
        Assert.NotNull(input.Subject.Occupation);
        var profile = alert.Profile with { Roles = [new ProfileRole("業務經理", "和平商業銀行", new PartialDate(2020))] };
        var r = IdentityDecisionPolicy.Decide(input.Subject, profile);
        Assert.Equal((ComparisonStatus.SubjectMissing, EvidenceBuilder.NotComparable),
            (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));
    }
}
