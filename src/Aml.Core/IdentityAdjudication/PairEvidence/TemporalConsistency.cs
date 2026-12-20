using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

// The ages TEMPORAL_ROLE reads; the gate also reads RoleConflict. AGE_IMPLAUSIBLE_AT_DOCUMENT (docs/domain/identity-rules.md#implausible-age-at-a-dated-document):
// no gate rule, an advisory hint on the TEMPORAL_ROLE evidence (user, 2026-11-27: a hint until real labelled Cases measure it).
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

    /// <summary>Item counts from 1; MaxAge is the customer's oldest age on that day.</summary>
    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    /// <summary>Silent for an item whose stated age or birth date fits the customer's: the item may be about the customer.</summary>
    internal static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, PairTexts texts)
    {
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || p.DatesOfBirth.Count > 0) return null;
        return Enumerable.Range(0, news.Count).Select(i => ImplausibleAgeInItem(s, p, dob, news, texts, i)).FirstOrDefault(a => a is not null);
    }

    private static DocumentAge? ImplausibleAgeInItem(ScreenedSubject s, SourceProfile p, PartialDate dob, IReadOnlyList<NewsItem> news, PairTexts texts, int i)
    {
        if (news[i].PublishedOn is not { Precision: DatePrecision.Day } on || dob.MaxAgeAt(on) >= MinimumRoleAge) return null;
        if (StatedAgeCheck.HoldsOpen(s, [news[i]], [texts.News[i]])
            || NewsStatedCheck.CheckBirthDate(s, p, [texts.Stated[i]], null)?.Detail == ReasonCodes.NewsBirthDateAgrees) return null;
        return texts.News[i].ChildRole is { } role ? new(i + 1, on, role, dob.MaxAgeAt(on)) : null;
    }

    /// <summary>The hint asks for a review that the hard conflict already settles.</summary>
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> WithoutAgeHint(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        if (e.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail != ReasonCodes.AgeImplausibleAtDocument) return e;
        var without = new Dictionary<EvidenceGroup, Evidence>(e);
        if (EvidenceBuilder.TemporalEvidence(pair.Subject, pair.Profile, pair.News, hint: false) is { } plain) without[EvidenceGroup.TemporalRole] = plain;
        else without.Remove(EvidenceGroup.TemporalRole);
        return without;
    }

    /// <summary>MaxAge negative: the customer was not yet born.</summary>
    public sealed record NotesAge(PartialDate On, string Act, int MaxAge, string Location);

    /// <summary>Silent when the notes state an age of the person: its reference date is not read.</summary>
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
