using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;

namespace Aml.Tests;

internal static class EmittedCodes
{
    public static IEnumerable<string> Of(CaseInput input, CaseAnalysis a)
    {
        var e = ExplanationBuilder.Build(input, a);
        var values = a.Alerts.SelectMany(h =>
                h.Identity.ReasonCodes.Concat(h.PairReasonCodes).Concat(h.Disposition.ReasonCodes).Concat(h.Disposition.PendingVerifications)
                .Concat(h.Identity.Evidence.Values.Select(v => v.Detail).OfType<string>())
                .Concat(h.Conditions.SelectMany(c => c.ReasonCodes.Concat(c.RiskCategories).Concat(new[] { c.PepType, c.LegalStageBasis }.OfType<string>())))
                .Concat(h.Profile.Findings.Written()).Concat(h.Identity.Findings ?? []).Concat(new[] { h.Identity.HardConflict }.OfType<string>()))
            .Concat(e.Alerts.SelectMany(h => h.DataQualityFindings
                .Concat(h.Comparison.Select(r => r.Difference).OfType<string>().SelectMany(d => d.Split('；')))
                .Concat(h.Sources.Select(s => s.UsedFor)).Concat(h.WouldChangeIf.Select(w => w.ReasonCode))))
            .Concat(input.Subject.Findings.Written());
        return values.Select(Aml.Core.SharedKernel.Codes.CodeTable.Key).Distinct();
    }
}
