using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.PairDates;

/// <summary>
/// docs/domain/identity-rules.md#dates: a date that is not real, or after the analysis date, is missing with a finding and
/// then never agrees, conflicts, supports or blocks. A record built directly (not read from an export) gets the first check here.
/// </summary>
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

        var subject = s with
        {
            DateOfBirth = Real(s.DateOfBirth, CustomerBirthField, subjectFindings),
            AccountOpenedOn = Real(s.AccountOpenedOn, "accountOpenedOn", subjectFindings),
            Employments = s.Employments is null ? null : [.. s.Employments.Select(e => e with { From = Real(e.From, "employments", subjectFindings), To = Real(e.To, "employments", subjectFindings) })],
        };
        var deaths = p.DeathDateCandidates?.Select(d => Real(d, "dateOfDeath", profileFindings)).OfType<PartialDate>().ToList();
        // Two different death dates that are real dates are a suspect death table, even when one is after the analysis
        // date; only a placeholder beside a real date is no second date.
        var differingDeaths = p.DeathDateCandidates?.Where(d => d.IsRealDate()).Distinct().Count() > 1;
        var profile = p with
        {
            DatesOfBirth = [.. p.DatesOfBirth.Select(d => Real(d, ProfileBirthField, profileFindings)).OfType<PartialDate>()],
            DateOfDeath = deaths is null ? Real(p.DateOfDeath, "dateOfDeath", profileFindings) : deaths is [var death] && !differingDeaths ? death : null,
            Findings = deaths is not null && !differingDeaths
                ? [.. p.Findings.Where(f => f != $"{Findings.Ambiguous}:{Findings.DateOfDeathField}")]
                : p.Findings,
            Roles = [.. p.Roles.Select(r => r with { From = Real(r.From, "roles", profileFindings), To = Real(r.To, "roles", profileFindings) })],
        };
        var items = news.Select(n => n with { PublishedOn = Real(n.PublishedOn, "publishedOn", newsFindings, publication: true) }).ToList();

        var all = subjectFindings.Concat(profileFindings).Concat(newsFindings).Distinct().ToList();
        if (all.Count == 0) return new(s, p, news, []);
        return new(
            subjectFindings.Count == 0 ? s : subject with { Findings = [.. s.Findings, .. subjectFindings.Distinct()] },
            profileFindings.Count == 0 ? p : profile with { Findings = [.. profile.Findings, .. profileFindings.Distinct()] },
            newsFindings.Count == 0 ? news : items,
            all);
    }

    internal static bool SuspectDeathChronology(SourceProfile p) =>
        p.DateOfDeath is { } death && p.DatesOfBirth.Any(b => Before(death, b));

    /// <summary>A missing month or day compares false (lifted operators), so an unknown part never orders two dates.</summary>
    public static bool Before(PartialDate a, PartialDate b) =>
        a.Year != b.Year ? a.Year < b.Year
        : a.Month != b.Month ? a.Month < b.Month
        : a.Day < b.Day;
}
