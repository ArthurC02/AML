using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.PairDates;

internal sealed class DateCheck(DateOnly? asOf)
{
    internal List<Finding> Found { get; } = [];

    internal PartialDate? Real(PartialDate? date, string field)
    {
        if (date is not { } d) return null;
        return d.IsRealDate() ? UpToAnalysis(d, field) : Dropped(Findings.Unparseable, field);
    }

    internal PartialDate? RealPublication(PartialDate? date, string field)
    {
        if (date is not { } d) return null;
        return d.IsRealPublicationDate() ? UpToAnalysis(d, field) : Dropped(Findings.Unparseable, field);
    }

    private PartialDate? UpToAnalysis(PartialDate date, string field) =>
        date.IsRealDate(asOf) ? date : Dropped(Findings.DateAfterAnalysisDate, field);

    private PartialDate? Dropped(string code, string field)
    {
        Found.Add(Finding.Of(code, field));
        return null;
    }
}
