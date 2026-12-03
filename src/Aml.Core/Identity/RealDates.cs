using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// The dates identity compares, each through the one check (<see cref="PartialDate.IsRealDate"/>; a publication date
/// <see cref="PartialDate.IsRealPublicationDate"/>): a date that is not a real date, or that is after the analysis date, is
/// missing, with a finding (UNPARSEABLE:&lt;field&gt; or DATE_AFTER_ANALYSIS_DATE:&lt;field&gt;) on the side it belongs to. It
/// then never agrees, conflicts, supports or blocks. A record read from an export has had the first check already;
/// a record built directly has it here, and the analysis date bounds both.
/// </summary>
internal static class RealDates
{
    /// <summary>The field names the birth dates' findings carry (DATE_AFTER_ANALYSIS_DATE:datesOfBirth …).</summary>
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
}
