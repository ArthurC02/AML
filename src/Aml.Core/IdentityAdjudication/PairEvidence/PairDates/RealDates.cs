using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.PairDates;

internal static class RealDates
{
    internal const string CustomerBirthField = "dateOfBirth";
    internal const string ProfileBirthField = "datesOfBirth";

    internal sealed record Pair(ScreenedSubject Subject, SourceProfile Profile, IReadOnlyList<NewsItem> News, IReadOnlyList<string> Findings);

    internal static Pair Keep(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf)
    {
        var subjectFindings = new List<string>();
        var profileFindings = new List<string>();
        var newsFindings = new List<string>();

        PartialDate? Real(PartialDate? date, string field, List<string> findings, bool publication = false)
        {
            if (date is not { } d) return null;
            if (!(publication ? d.IsRealPublicationDate() : d.IsRealDate()))
            {
                findings.Add($"{Findings.Unparseable}:{field}");
                return null;
            }
            if (d.IsRealDate(asOf)) return d;
            findings.Add($"{Findings.DateAfterAnalysisDate}:{field}");
            return null;
        }

        var subject = SubjectWithRealDates(s, (d, field) => Real(d, field, subjectFindings));
        var profile = ProfileWithRealDates(p, (d, field) => Real(d, field, profileFindings));
        var items = news.Select(n => n with { PublishedOn = Real(n.PublishedOn, "publishedOn", newsFindings, publication: true) }).ToList();

        var all = subjectFindings.Concat(profileFindings).Concat(newsFindings).Distinct().ToList();
        if (all.Count == 0) return new(s, p, news, []);
        return new(
            subjectFindings.Count == 0 ? s : subject with { Findings = [.. s.Findings, .. subjectFindings.Distinct()] },
            profileFindings.Count == 0 ? p : profile with { Findings = [.. profile.Findings, .. profileFindings.Distinct()] },
            newsFindings.Count == 0 ? news : items,
            all);
    }

    private static ScreenedSubject SubjectWithRealDates(ScreenedSubject s, Func<PartialDate?, string, PartialDate?> real) => s with
    {
        DateOfBirth = real(s.DateOfBirth, CustomerBirthField),
        AccountOpenedOn = real(s.AccountOpenedOn, "accountOpenedOn"),
        Employments = s.Employments is null ? null : [.. s.Employments.Select(e => e with { From = real(e.From, "employments"), To = real(e.To, "employments") })],
    };

    private static SourceProfile ProfileWithRealDates(SourceProfile p, Func<PartialDate?, string, PartialDate?> real)
    {
        var deaths = p.DeathDateCandidates?.Select(d => real(d, "dateOfDeath")).OfType<PartialDate>().ToList();
        var differingDeaths = p.DeathDateCandidates?.Where(d => d.IsRealDate()).Distinct().Count() > 1;
        return p with
        {
            DatesOfBirth = [.. p.DatesOfBirth.Select(d => real(d, ProfileBirthField)).OfType<PartialDate>()],
            DateOfDeath = deaths is null ? real(p.DateOfDeath, "dateOfDeath") : deaths is [var death] && !differingDeaths ? death : null,
            Findings = deaths is not null && !differingDeaths
                ? [.. p.Findings.Where(f => f != $"{Findings.Ambiguous}:{Findings.DateOfDeathField}")]
                : p.Findings,
            Roles = [.. p.Roles.Select(r => r with { From = real(r.From, "roles"), To = real(r.To, "roles") })],
        };
    }

    internal static bool SuspectDeathChronology(SourceProfile p) =>
        p.DateOfDeath is { } death && p.DatesOfBirth.Any(b => Before(death, b));

    public static bool Before(PartialDate a, PartialDate b) =>
        a.Year != b.Year ? a.Year < b.Year
        : a.Month != b.Month ? a.Month < b.Month
        : a.Day < b.Day;
}
