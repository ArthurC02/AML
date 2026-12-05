using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

// The advisory implausible age at a dated document or at an event the Profile notes date (AGE_IMPLAUSIBLE_AT_DOCUMENT):
// no gate rule, a hint carried on the TEMPORAL_ROLE evidence.
public static partial class HardConflictGate
{
    /// <summary>The attached item that grounds the hint: its place (from 1), its header date, the role read and the customer's oldest age that day.</summary>
    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    /// <summary>
    /// Implausible age at a dated document, advisory (user, 2026-11-27: a hint until real labelled Cases measure it; it is
    /// no hard conflict and never concludes): the customer, born on a known day, was under <see cref="MinimumRoleAge"/> at
    /// most on the header date (to the day) of an attached item in which the rules read for the Profile person, under a full
    /// name form (<see cref="StatedAges.IsFullForm"/>), a role a child cannot hold (<see cref="NewsStated.ChildRole"/>);
    /// a customer born after the header date (a negative age) too. One such item is enough. Silent when the Profile has a
    /// DOB of its own (the birth-date rules decide), and for an item whose stated age is compatible or stated birth date
    /// agrees with the customer's (the item may be about the customer).
    /// </summary>
    public static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        ImplausibleAgeAtDocument(s, p, news, PairTexts.Of(PairTexts.ReadNews(p, news)));

    /// <param name="texts">The pair's news readings, in the order of <paramref name="news"/> (<see cref="PairTexts"/>), read once for the pair.</param>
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

    /// <summary>The notes' event that grounds the hint: its date, the act word read, the customer's oldest age then (negative: not yet born) and the sentence's place.</summary>
    public sealed record NotesAge(PartialDate On, string Act, int MaxAge, string Location);

    /// <summary>
    /// The same advisory hint from the Profile's own English notes: the customer, born on a known day, was under
    /// <see cref="MinimumRoleAge"/> at most at the earliest event the notes date for the Profile person
    /// (<see cref="NotesEvents"/>), or not yet born. An event dated to the year only suffices: the oldest age is taken over
    /// every day it can stand for. Silent when the Profile has a DOB of its own, has no Latin name form, when the notes state
    /// an age of the person (its reference date is not read), or a birth date within
    /// <see cref="EvidenceBuilder.DobToleranceYears"/> years of the customer's.
    /// </summary>
    public static NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) => ImplausibleAgeInNotes(s, p, ReadNotes(s, p));

    /// <param name="notes">The pair's notes, read once (<see cref="ReadNotes"/>).</param>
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
