using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication;

public sealed record ScreenedPair(ScreenedSubject Subject, SourceProfile Profile, IReadOnlyList<NewsItem> News, DateOnly AsOf)
{
    internal bool DiedBeforeAccountOpening() =>
        Subject is { Role: SubjectRole.Customer, IsEntity: false, AccountOpenedOn: { } opened } && Profile.DateOfDeath is { } death && death.IsBefore(opened);

    internal bool ReadsNotes() =>
        Subject.DateOfBirth is not null && Profile.DatesOfBirth.Count == 0 && Profile.Notes is not null && Profile.LatinNames().Count > 0;

    internal bool HasDirectIdentifierOnBothSides()
    {
        var fullBirthDates = Subject.DateOfBirth?.Precision == DatePrecision.Day && Profile.DatesOfBirth.Any(d => d.Precision == DatePrecision.Day);
        return fullBirthDates || Subject.Identification is { } own && (Profile.Identifications ?? []).Any(listed => listed.IsComparableWith(own, person: true));
    }
}
