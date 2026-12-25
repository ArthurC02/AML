using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Lookups;

/// <summary>The birth years a page's stated values allow a person, from the earliest to the latest of any value.</summary>
public readonly record struct StatedBirthYears(int Min, int Max)
{
    /// <summary>The bank's tolerance on a stated value; two dates in years two apart can be little more than a year apart.</summary>
    public const int ToleranceYears = 2;

    /// <summary>True only where the bank's own rule would conclude NO_MATCH (system-overview.md#the-flow-a-lookup); in doubt, false.
    /// A published ID number is one the bank could still compare.</summary>
    public static bool LeaveOut(PageRecord page, PagePerson person, int? birthYear, DateOnly today) =>
        birthYear is { } year && EveryDayIsReal(year, today) && !person.Identifiers.Any(i => i.Kind == NewsIdentifierKind.IdNumber)
        && Of(page, person, today) is { } stated && stated.AllFarFrom(year);

    private bool AllFarFrom(int birthYear) => birthYear - Max > ToleranceYears || Min - birthYear > ToleranceYears;

    // The bank concludes nothing on a placeholder (1899-12-31, 1900-01-01) or a day to come, and the year does not say which day
    // it is. Each is a year's first or last day, or has that day after it.
    private static bool EveryDayIsReal(int year, DateOnly today) => new PartialDate(year, 1, 1).IsRealDate(today) && new PartialDate(year, 12, 31).IsRealDate(today);

    /// <summary>Null unless the bank's rule could conclude from them today: nothing stated, no full name form, a read that stopped,
    /// an age with no publication day to count from. Read from the text as the bank reads it, since a person's one stated age
    /// hides a second.</summary>
    /// <param name="today">No later than the bank's own day.</param>
    public static StatedBirthYears? Of(PageRecord page, PagePerson person, DateOnly today)
    {
        var names = person.UnmaskedNames();
        if (page.Text is null || !StatedAges.SearchesEveryName(names)) return null;
        var stated = NewsStated.Read(TextFolding.ForReading(page.Text), names);
        if (!stated.ReadsCompletely) return null;
        var reported = page is { PublishedOnSource: not PublicationSource.UpdateDate, PublishedOn: { Precision: DatePrecision.Day } on } && on.IsRealPublicationDate()
            ? on.LatestDay : (DateOnly?)null;
        var fullFormDates = Dates(stated.FullFormBirthDates).ToList();
        if (!fullFormDates.Exists(d => d.IsRealDate(today)) && (reported is null || reported > today || stated.FullFormAges.All(a => a.StatedAtEventTime || a.Uncertain))) return null;

        // Every value the bank compares, now or on a later day, the uncertain too: one near the customer's holds the person open there.
        var years = Dates(stated.Identifiers.Where(i => i.Kind == NewsIdentifierKind.BirthDate).Select(i => i.Text).OfType<string>()).Concat(fullFormDates)
            .Select(d => new StatedBirthYears(d.Year, d.Year))
            .Concat(reported is { } day ? stated.Ages.Concat(stated.FullFormAges).Where(a => !a.StatedAtEventTime).Select(a => AllowedBy(a, day)) : [])
            .ToList();
        return new(years.Min(y => y.Min), years.Max(y => y.Max));
    }

    private static IEnumerable<PartialDate> Dates(IEnumerable<string> texts) => texts.Select(NewsBirthDates.Parse).OfType<PartialDate>().Where(d => d.IsRealDate());

    private static StatedBirthYears AllowedBy(StatedAge age, DateOnly reported) =>
        new(reported.AddYears(-((age.Upper ?? age.Age) + 1)).AddDays(1).Year, reported.AddYears(-age.Age).Year);
}
