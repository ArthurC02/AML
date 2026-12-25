using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Lookups;

public readonly record struct StatedBirthYears(int Min, int Max)
{
    public const int ToleranceYears = 2;

    public static bool LeaveOut(DocumentRecord document, DocumentPerson person, int? birthYear, DateOnly today) =>
        birthYear is { } year && EveryDayIsReal(year, today) && !person.Identifiers.Any(i => i.Kind == NewsIdentifierKind.IdNumber)
        && Of(document, person, today) is { } stated && stated.AllFarFrom(year);

    private bool AllFarFrom(int birthYear) => birthYear - Max > ToleranceYears || Min - birthYear > ToleranceYears;

    private static bool EveryDayIsReal(int year, DateOnly today) => new PartialDate(year, 1, 1).IsRealDate(today) && new PartialDate(year, 12, 31).IsRealDate(today);

    public static StatedBirthYears? Of(DocumentRecord document, DocumentPerson person, DateOnly today)
    {
        var names = person.UnmaskedNames();
        if (document.Text is null || !StatedAges.SearchesEveryName(names)) return null;
        var stated = NewsStated.Read(TextFolding.ForReading(document.Text), names);
        if (!stated.ReadsCompletely) return null;
        var reported = document is { PublishedOnSource: not PublicationSource.UpdateDate, PublishedOn: { Precision: DatePrecision.Day } on } && on.IsRealPublicationDate()
            ? on.LatestDay : (DateOnly?)null;
        var fullFormDates = Dates(stated.FullFormBirthDates).ToList();
        if (!fullFormDates.Exists(d => d.IsRealDate(today)) && (reported is null || reported > today || stated.FullFormAges.All(a => a.StatedAtEventTime || a.Uncertain))) return null;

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
