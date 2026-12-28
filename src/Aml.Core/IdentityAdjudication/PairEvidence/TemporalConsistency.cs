using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

public static class TemporalConsistency
{
    public const int MinimumRoleAge = IdentityParameters.MinimumRoleAge;

    public static string? RoleConflict(PartialDate dob, SourceProfile p)
    {
        if (dob.Precision != DatePrecision.Day) return null;
        var roleStarts = p.Roles.Where(r => r.From is not null).Select(r => (Role: r, From: r.From!.Value)).ToList();
        if (roleStarts.Any(x => dob.MaxAgeAt(x.From) < MinimumRoleAge)) return ReasonCodes.ImpossibleAgeAtReportedEvent;
        if (roleStarts.Any(x => TaiwanIdentity.AdultOnlyTitles.Contains(x.Role.Title.Trim()) && dob.MaxAgeAt(x.From) < TaiwanIdentity.AdultAgeIn(x.From.Year)))
            return ReasonCodes.ImpossibleRoleAtReportedEvent;
        return null;
    }

    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    internal static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<ReadItem> news) =>
        s.DateOfBirth is not { Precision: DatePrecision.Day } || p.DatesOfBirth.Count > 0 ? null
        : news.Select(n => ImplausibleAgeInItem(s, p, n)).FirstOrDefault(a => a is not null);

    private static DocumentAge? ImplausibleAgeInItem(ScreenedSubject s, SourceProfile p, ReadItem news)
    {
        if (s.DateOfBirth is not { } dob || news.Item.PublishedOn is not { Precision: DatePrecision.Day } on || dob.MaxAgeAt(on) >= MinimumRoleAge) return null;
        if (StatedAgeCheck.HoldsOpen(s, [news]) || NewsStatedCheck.CheckBirthDate(s, p, [news])?.Detail == ReasonCodes.NewsBirthDateAgrees) return null;
        return news.Stated.ChildRole is { } role ? new(news.Number, on, role, dob.MaxAgeAt(on)) : null;
    }

    internal static Evidence? AgeHint(CandidatePair pair)
    {
        var (s, p, texts) = (pair.Subject, pair.Profile, pair.Texts);
        if (ImplausibleAgeAtDocument(s, p, texts.News) is { } d) return Implausible(EvidenceNoteWords.AgeAtNewsItem(d), texts.News[d.Item - 1].SourceId);
        return ImplausibleAgeInNotes(s, p, texts.Notes) is { } n ? Implausible(EvidenceNoteWords.AgeInNotes(n), NewsItem.NotesSourceId(p.ProfileKey)) : null;
    }

    private static Evidence Implausible(string note, string source) =>
        new(EvidenceGroup.TemporalRole, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument, note, [source]);

    internal static Evidence? YoungestAtEvent(CandidatePair pair)
    {
        const EvidenceGroup g = EvidenceGroup.TemporalRole;
        if (pair.Subject.DateOfBirth is not { Precision: DatePrecision.Day } dob) return null;
        List<PartialDate> events = [.. pair.Profile.Roles.Select(r => r.From).Concat(pair.Texts.News.Select(n => n.Item.PublishedOn)).OfType<PartialDate>()];
        if (events.Count == 0) return null;
        var youngest = events.Min(d => dob.MaxAgeAt(d));
        var note = EvidenceNoteWords.YoungestAtEvent(youngest);
        return youngest >= MinimumRoleAge
            ? new(g, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.TemporallyPlausible, note)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, null, note);
    }

    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> WithoutAgeHint(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        if (e.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail != ReasonCodes.AgeImplausibleAtDocument) return e;
        var without = new Dictionary<EvidenceGroup, Evidence>(e);
        if (YoungestAtEvent(pair) is { } plain) without[EvidenceGroup.TemporalRole] = plain;
        else without.Remove(EvidenceGroup.TemporalRole);
        return without;
    }

    public sealed record NotesAge(PartialDate On, string Act, int MaxAge, string Location);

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
