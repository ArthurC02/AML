using Aml.Contracts.PublicTextReading;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Lookups;

public sealed record JudgmentQuery(PersonAsked Person, bool EveryNameSent)
{
    public static JudgmentQuery Of(ScreenedSubject subject, DateOnly today)
    {
        List<string> names = [.. subject.Names.Where(NameComparison.IsName).Distinct(StringComparer.Ordinal)];
        List<string> sent = [.. names.Where(IsWhole).Take(LookupPersonsRequest.MaxNameForms)];
        return new(new(sent, BirthYearOf(subject.DateOfBirth, today)), sent.Count > 0 && sent.Count == names.Count);
    }

    private static bool IsWhole(string name) => name.Length <= LookupPersonsRequest.MaxNameFormLength && !TextFolding.Nfkc(name).Any(c => TextCharacters.IsMaskSymbol(c) || c == '*');

    private static int? BirthYearOf(PartialDate? birth, DateOnly today) =>
        birth is { Precision: DatePrecision.Day } day && day.IsRealDate(today) ? day.Year : null;
}
