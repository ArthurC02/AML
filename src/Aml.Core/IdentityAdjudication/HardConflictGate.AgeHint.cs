using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

// AGE_IMPLAUSIBLE_AT_DOCUMENT (docs/domain/identity-rules.md#implausible-age-at-a-dated-document): no gate rule, an
// advisory hint on the TEMPORAL_ROLE evidence (user, 2026-11-27: a hint until real labelled Cases measure it).
public static partial class HardConflictGate
{
    /// <summary>Item counts from 1; MaxAge is the customer's oldest age on that day.</summary>
    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    /// <summary>Silent for an item whose stated age or birth date fits the customer's: the item may be about the customer.</summary>
    public static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        ImplausibleAgeAtDocument(s, p, news, PairTexts.Of(PairTexts.ReadNews(p, news)));

    internal static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, PairTexts texts)
    {
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || p.DatesOfBirth.Count > 0) return null;
        for (var i = 0; i < news.Count; i++)
        {
            if (news[i].PublishedOn is not { Precision: DatePrecision.Day } on || dob.MaxAgeAt(on) >= MinimumRoleAge) continue;
            if (StatedAgeCheck.HoldsOpen(s, [news[i]], [texts.News[i]])
                || NewsStatedCheck.CheckBirthDate(s, p, [texts.Stated[i]], null)?.Detail == ReasonCodes.NewsBirthDateAgrees) continue;
            if (texts.News[i].ChildRole is { } role) return new(i + 1, on, role, dob.MaxAgeAt(on));
        }
        return null;
    }

    /// <summary>MaxAge negative: the customer was not yet born.</summary>
    public sealed record NotesAge(PartialDate On, string Act, int MaxAge, string Location);

    /// <summary>Silent when the notes state an age of the person: its reference date is not read.</summary>
    public static NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) => ImplausibleAgeInNotes(s, p, ReadNotes(s, p));

    internal static NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p, NotesEvents.Reading? notes)
    {
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || p.DatesOfBirth.Count > 0 || p.Notes is null) return null;
        if (notes is not { Events.Count: > 0 } r || r.StatesAge
            || r.BirthDates.Any(b => !dob.IsMoreThanYearsApart(b, EvidenceBuilder.DobToleranceYears))) return null;
        var first = r.Events.MinBy(e => dob.MaxAgeAt(e.On))!;
        var age = dob.MaxAgeAt(first.On);
        return age < MinimumRoleAge ? new(first.On, first.Act, age, first.Location) : null;
    }
}
