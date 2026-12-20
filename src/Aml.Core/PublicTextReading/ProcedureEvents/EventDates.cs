using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>An event's date as written, resolved to a day, month or year (watchlist-and-adverse-information.md#news-digest).</summary>
internal static partial class EventDates
{
    // Against the publication date (HeidelTime's news strategy). With no bound the year is taken as written: the wall
    // clock would make the same text read differently by the day it is run.
    public static PartialDate? Resolve(string? raw, PartialDate? published, int? latestYear)
    {
        if (raw is null) return null;
        var t = raw.Replace('（', '(').Replace('）', ')'); // the text is read folded: its digits are ASCII
        if (AbsoluteDate().Match(t) is { Success: true } a) return AbsoluteDay(a, latestYear);
        if (published is not { } p || p.Year < 1800) return null;
        if (MonthDay().Match(t) is { Success: true } md) return MonthDayBefore(md, p);
        if (DayOfMonth().Match(t) is { Success: true } dm && p is { Month: { } m0, Day: { } d0 })
        {
            var day = Number(dm.Groups["d"]);
            var month = new DateOnly(p.Year, m0, 1);
            return LatestMonthWith(day > d0 ? month.AddMonths(-1) : month, day);
        }
        return RelativeDay(t, p) ?? RelativeYearOrMonth(t, p);
    }

    private static PartialDate? AbsoluteDay(Match a, int? latestYear)
    {
        var year = Number(a.Groups["y"]);
        if (a.Groups["roc"].Success || year < PartialDate.FirstGregorianYear) year += 1911;
        return latestYear is not { } latest || year <= latest + 1 ? Day(year, Number(a.Groups["m"]), a.Groups["d"].Success ? Number(a.Groups["d"]) : null) : null;
    }

    private static PartialDate? MonthDayBefore(Match md, PartialDate p)
    {
        var month = Number(md.Groups["m"]);
        int? day = md.Groups["d"].Success ? Number(md.Groups["d"]) : null;
        if (md.Groups["rel"].Success) return Day(md.Groups["rel"].Value == EventWords.LastYearMark ? p.Year - 1 : p.Year, month, day);
        var year = p.Month is { } pm && (month > pm || month == pm && day > (p.Day ?? 31)) ? p.Year - 1 : p.Year;
        return LatestYearWith(year, month, day);
    }

    private static PartialDate? RelativeDay(string t, PartialDate p)
    {
        if (p is not { Month: { } mm, Day: { } dd }) return null;
        var today = new DateOnly(p.Year, mm, dd);
        DateOnly? back = EventWords.DaysBack.TryGetValue(t, out var days) ? today.AddDays(-days) : null;
        return back is { } b ? new PartialDate(b.Year, b.Month, b.Day) : null;
    }

    private static PartialDate? RelativeYearOrMonth(string t, PartialDate p) => t switch
    {
        EventWords.LastYear => new PartialDate(p.Year - 1),
        EventWords.ThisYear => new PartialDate(p.Year),
        EventWords.LastMonth when p.Month is { } um => um == 1 ? new PartialDate(p.Year - 1, 12) : new PartialDate(p.Year, um - 1),
        EventWords.ThisMonth when p.Month is { } bm => new PartialDate(p.Year, bm),
        _ => null,
    };

    private static int Number(Group g) => int.Parse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture);

    // 2月29日 goes back to the last leap year.
    private static PartialDate? LatestYearWith(int year, int month, int? day)
    {
        PartialDate? found = null;
        for (var back = 0; back < 8 && found is null; back++) found = Day(year - back, month, day);
        return found;
    }

    // 31日 published on 1 March is 31 January.
    private static PartialDate? LatestMonthWith(DateOnly month, int day)
    {
        PartialDate? found = null;
        for (var back = 0; back < 3 && found is null; back++, month = month.AddMonths(-1)) found = Day(month.Year, month.Month, day);
        return found;
    }

    private static PartialDate? Day(int year, int month, int? day) =>
        month is < 1 or > 12 || year is < 1800 or > 9999 ? null
        : day is null ? new PartialDate(year, month)
        : day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new PartialDate(year, month, day) : null;

    // [0-9], not \d (the date is read half-width): extraction-and-normalization.md#text-cleaning.
    [GeneratedRegex(@"^(?<roc>民國)?(?<y>[0-9]{2,4})年(?<m>[0-9]{1,2})月(?:(?<d>[0-9]{1,2})日)?$")]
    private static partial Regex AbsoluteDate();

    [GeneratedRegex(@"^(?:(?<rel>去|今)年)?(?<m>[0-9]{1,2})月(?:(?<d>[0-9]{1,2})日)?$")]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"^(?:[昨今前]\()?(?<d>[0-9]{1,2})\)?日$")]
    private static partial Regex DayOfMonth();
}
