using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PartiesAndLists.Parties;

internal enum PeriodOverlap { None, Possible, Certain }

public sealed record Employment(string Organization, string? Title, PartialDate? From, PartialDate? To)
{
    internal PeriodOverlap OverlapWith(Employment other)
    {
        if (From is not { } from || other.From is not { } otherFrom) return PeriodOverlap.None;
        var (start, otherStart, end, otherEnd) = (Bounds(from), Bounds(otherFrom), EndBounds(To), EndBounds(other.To));
        var endsBeforeItStarts = start.First > end.Last || otherStart.First > otherEnd.Last;
        if (endsBeforeItStarts || start.First > otherEnd.Last || otherStart.First > end.Last) return PeriodOverlap.None;
        var bothEnded = To is not null && other.To is not null;
        return bothEnded && start.Last <= otherEnd.First && otherStart.Last <= end.First ? PeriodOverlap.Certain : PeriodOverlap.Possible;
    }

    private static (DateOnly First, DateOnly Last) Bounds(PartialDate date) => (date.EarliestDay, date.LatestDay);

    private static (DateOnly First, DateOnly Last) EndBounds(PartialDate? date) => date is { } end ? Bounds(end) : (DateOnly.MaxValue, DateOnly.MaxValue);
}
