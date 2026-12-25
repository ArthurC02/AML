using Aml.Contracts.PublicTextReading;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Services.Cases.CaseJobs;

/// <param name="EveryNameSent">False when a name of the subject is not among the forms, so not finding it says nothing.</param>
public sealed record JudgmentQuery(IReadOnlyList<string> NameForms, int? BirthYear, bool EveryNameSent)
{
    public static JudgmentQuery Of(ScreenedSubject subject, DateOnly today)
    {
        List<string> names = [.. subject.Names.Where(NameComparison.IsName).Distinct(StringComparer.Ordinal)];
        List<string> sent = [.. names.Where(IsWhole).Take(LookupPersonsRequest.MaxNameForms)];
        return new(sent, BirthYearOf(subject.DateOfBirth, today), sent.Count > 0 && sent.Count == names.Count);
    }

    // A masked name's key is of no person: nobody would be found under it.
    private static bool IsWhole(string name) => name.Length <= LookupPersonsRequest.MaxNameFormLength && !TextFolding.Nfkc(name).Any(c => TextCharacters.IsMaskSymbol(c) || c == '*');

    private static int? BirthYearOf(PartialDate? birth, DateOnly today) =>
        birth is { Precision: DatePrecision.Day } day && day.IsRealDate(today) ? day.Year : null;
}
