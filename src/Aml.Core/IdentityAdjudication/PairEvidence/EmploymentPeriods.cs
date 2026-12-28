using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class EmploymentPeriods
{
    internal enum Overlap { None, Possible, Certain }

    internal static IEnumerable<Employment> Of(SourceProfile p) =>
        p.Roles.Select(r => new Employment(r.Organization, r.Title, r.From, r.To))
            .Concat(p.Relationships.Where(r => r.IsEmployer()).Select(r => new Employment(r.Name, null, null, null)));

    internal static Overlap Compare(Employment a, Employment b)
    {
        if (a.From is not { } aFrom || b.From is not { } bFrom) return Overlap.None;

        var aStart = DateBounds(aFrom);
        var bStart = DateBounds(bFrom);
        var aEnd = EndBounds(a.To);
        var bEnd = EndBounds(b.To);
        if (aStart.First > aEnd.Last || bStart.First > bEnd.Last) return Overlap.None;

        if (a.To is not null && b.To is not null
            && aStart.Last <= bEnd.First && bStart.Last <= aEnd.First)
            return Overlap.Certain;

        return aStart.First <= bEnd.Last && bStart.First <= aEnd.Last
            ? Overlap.Possible
            : Overlap.None;
    }

    private static (DateOnly First, DateOnly Last) DateBounds(PartialDate date) =>
        (date.EarliestDay, date.LatestDay);

    private static (DateOnly First, DateOnly Last) EndBounds(PartialDate? date) =>
        date is { } value ? DateBounds(value) : (DateOnly.MaxValue, DateOnly.MaxValue);
}
