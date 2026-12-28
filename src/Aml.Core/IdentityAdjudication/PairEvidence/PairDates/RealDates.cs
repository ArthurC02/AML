using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.PairDates;

internal static class RealDates
{
    internal const string CustomerBirthField = "dateOfBirth";
    internal const string ProfileBirthField = "datesOfBirth";

    internal sealed record Pair(ScreenedPair Kept, SuppliedBirth Supplied, IReadOnlyList<Finding> Findings)
    {
        internal ScreenedSubject Subject => Kept.Subject;

        internal SourceProfile Profile => Kept.Profile;
    }

    internal static Pair Keep(ScreenedPair supplied)
    {
        var (s, p, news, asOf) = supplied;
        var (subjectDates, profileDates, newsDates) = (new DateCheck(asOf), new DateCheck(asOf), new DateCheck(asOf));
        var subject = SubjectWithRealDates(s, subjectDates);
        var profile = ProfileWithRealDates(p, profileDates);
        var items = news.Select(n => n with { PublishedOn = newsDates.RealPublication(n.PublishedOn, "publishedOn") }).ToList();
        var kept = new ScreenedPair(
            subjectDates.Found.Count == 0 ? s : subject with { Findings = [.. s.Findings, .. subjectDates.Found.Distinct()] },
            profileDates.Found.Count == 0 ? p : profile with { Findings = [.. profile.Findings, .. profileDates.Found.Distinct()] },
            newsDates.Found.Count == 0 ? news : items,
            asOf);
        return new(kept, SuppliedBirth.Of(s, p), [.. subjectDates.Found.Concat(profileDates.Found).Concat(newsDates.Found).Distinct()]);
    }

    private static ScreenedSubject SubjectWithRealDates(ScreenedSubject s, DateCheck dates) => s with
    {
        DateOfBirth = dates.Real(s.DateOfBirth, CustomerBirthField),
        AccountOpenedOn = dates.Real(s.AccountOpenedOn, "accountOpenedOn"),
        Employments = s.Employments is null ? null
            : [.. s.Employments.Select(e => e with { From = dates.Real(e.From, "employments"), To = dates.Real(e.To, "employments") })],
    };

    private static SourceProfile ProfileWithRealDates(SourceProfile p, DateCheck dates)
    {
        var deaths = p.DeathDateCandidates?.Select(d => dates.Real(d, "dateOfDeath")).OfType<PartialDate>().ToList();
        var differingDeaths = p.DeathDateCandidates?.Where(d => d.IsRealDate()).Distinct().Count() > 1;
        return p with
        {
            DatesOfBirth = [.. p.DatesOfBirth.Select(d => dates.Real(d, ProfileBirthField)).OfType<PartialDate>()],
            DateOfDeath = deaths switch
            {
                null => dates.Real(p.DateOfDeath, "dateOfDeath"),
                [var death] when !differingDeaths => death,
                _ => null,
            },
            Findings = deaths is not null && !differingDeaths
                ? [.. p.Findings.Where(f => f != Finding.DeathDatesDiffer)]
                : p.Findings,
            Roles = [.. p.Roles.Select(r => r with { From = dates.Real(r.From, "roles"), To = dates.Real(r.To, "roles") })],
        };
    }

    internal static bool SuspectDeathChronology(SourceProfile p) =>
        p.DateOfDeath is { } death && p.DatesOfBirth.Any(b => Before(death, b));

    public static bool Before(PartialDate a, PartialDate b)
    {
        if (a.Year != b.Year) return a.Year < b.Year;
        return a.Month != b.Month ? a.Month < b.Month : a.Day < b.Day;
    }
}
