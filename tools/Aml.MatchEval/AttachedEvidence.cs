using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static string ReviewCause(ScreenedSubject s, SourceProfile profile, LayerPair pair, DateOnly date)
    {
        var identity = pair.Identity;
        var validDates = profile.DatesOfBirth.Distinct().Where(d => d.IsRealDate(date)).ToArray();
        var birth = BirthLevel(s.DateOfBirth, validDates, date);
        string[] fields = [birth, GroupLevel(identity, EvidenceGroup.Gender), GroupLevel(identity, EvidenceGroup.Nationality),
            DocLevel(s, profile), AddressLevel(s, profile, identity), WorkLevel(s, profile), ExtraLevel(identity)];
        bool differs = fields.Any(f => f is "different" or "within-year-different" or "conflict");
        bool nameDiffers = identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Status == ComparisonStatus.Conflict || pair.NameDiffers;
        bool agrees = !differs && !nameDiffers && pair.Strict == StrictGrade.SameName && fields.Any(f => f != "missing") &&
            fields.All(f => f is "missing" or "agree" || f.EndsWith("-agree", StringComparison.Ordinal));
        if (fields.All(f => f == "missing")) return NameOnlyCause(s, profile, validDates, date);
        if (s.DateOfBirth is { } d && d.IsRealDate(date) && validDates.Length > 0 && (!d.Day.HasValue || validDates.All(b => !b.Day.HasValue)))
            return "4-partial-birth/" + (d.Month.HasValue && validDates.Any(b => b.Month.HasValue) ? "month" : "year");
        if (agrees) return "5-agreement/" + AgreementCause(identity, birth);
        if ((differs || nameDiffers) && identity.HardConflict == null) return "6-disagreement";
        return "7-other/" + string.Join("+", identity.ReasonCodes.Order(StringComparer.Ordinal));
    }

    private static string AgreementCause(IdentityResult identity, string birth)
    {
        if (identity.ReasonCodes.Contains("COMMON_NAME_NO_DIRECT_MATCH")) return "common-name";
        return birth != "day-agree" ? "no-full-date" : "policy";
    }

    private static string NameOnlyCause(ScreenedSubject s, SourceProfile profile, PartialDate[] validDates, DateOnly date)
    {
        List<string> missing = [];
        void Side(string field, bool bank, bool listed)
        {
            if (!bank) missing.Add(field + "-customer");
            if (!listed) missing.Add(field + "-profile");
        }
        Side("dob", s.DateOfBirth is { } d && d.IsRealDate(date), validDates.Length > 0);
        Side("gender", s.Gender is Gender.Male or Gender.Female, profile.Gender is Gender.Male or Gender.Female);
        Side("nationality", s.Nationalities.Count > 0, profile.Citizenship.Count > 0);
        return "3-name-only/" + string.Join("+", missing);
    }

    private static string DocLevel(ScreenedSubject s, SourceProfile profile)
    {
        bool agrees = false, differs = false;
        foreach (var (own, other) in IdentityDecisionPolicy.SearchIdentifications(s)
            .SelectMany(o => (profile.Identifications ?? []).Select(p => (o, p))))
        {
            if (own.IssuingCountryAmbiguous || other.IssuingCountryAmbiguous || !EvidenceBuilder.AreComparable(own, other) ||
                IdentificationNumbers.ComparableKey(own.Number, own.Type) is not { } x ||
                IdentificationNumbers.ComparableKey(other.Number, other.Type) is not { } y) continue;
            if (x == y) agrees = true; else differs = true;
        }
        if (agrees) return "agree";
        return differs ? "different" : "missing";
    }

    private static string BirthLevel(PartialDate? bd, PartialDate[] validDates, DateOnly date)
    {
        if (bd is not { } valid || !valid.IsRealDate(date) || validDates.Length == 0) return "missing";
        var nearest = validDates.OrderBy(d => Math.Abs(d.Year - valid.Year))
            .ThenByDescending(d => d.Month.HasValue && d.Month == valid.Month)
            .ThenByDescending(d => d.Day.HasValue && d.Day == valid.Day).First();
        if (Math.Abs(nearest.Year - valid.Year) > 0) return "different";
        if (valid.Month.HasValue && nearest.Month.HasValue && valid.Month != nearest.Month ||
            valid.Day.HasValue && nearest.Day.HasValue && valid.Day != nearest.Day) return "within-year-different";
        if (!valid.Month.HasValue || !nearest.Month.HasValue) return "year-agree";
        return !valid.Day.HasValue || !nearest.Day.HasValue ? "month-agree" : "day-agree";
    }

    private static string GroupLevel(IdentityResult identity, EvidenceGroup group) =>
        identity.Evidence.GetValueOrDefault(group)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Conflict => "different",
            _ => "missing"
        };

    private static string ExtraLevel(IdentityResult identity)
    {
        var extra = identity.Evidence.Values.Where(e => e.Group is not (EvidenceGroup.Name or EvidenceGroup.Gender or EvidenceGroup.Nationality
            or EvidenceGroup.DateOfBirth or EvidenceGroup.Document or EvidenceGroup.Address or EvidenceGroup.Employment)).ToArray();
        bool extraDifference = extra.Any(e => e.Direction == Direction.Conflict || e.Status == ComparisonStatus.Conflict ||
            e.Detail is ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference or ReasonCodes.AgeDifferenceAtReport);
        bool otherConflict = identity.Evidence.Values.Any(e => e.Direction == Direction.Conflict &&
            e.Group is not (EvidenceGroup.Name or EvidenceGroup.DateOfBirth or EvidenceGroup.Gender or EvidenceGroup.Nationality or EvidenceGroup.Document or EvidenceGroup.Address)) ||
            identity.HardConflict is not (null or ReasonCodes.FullDobConflict or ReasonCodes.DobConflict or ReasonCodes.GenderConflict or ReasonCodes.NationalIdConflict or ReasonCodes.DocumentIdentityConflict);
        if (extraDifference || otherConflict) return "conflict";
        return extra.Any(e => e.IsSupport) ? "agree" : "missing";
    }

    private static string AddressLevel(ScreenedSubject s, SourceProfile profile, IdentityResult identity)
    {
        string address = identity.Evidence.GetValueOrDefault(EvidenceGroup.Address)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Partial => "partial",
            ComparisonStatus.Conflict => "conflict",
            _ => "missing"
        };
        if (!profile.AddressCountries.Contains("TW")) return address;
        var own = s.Addresses.Where(a => a.Country == "TW" && !a.Conflict)
            .Select(a => TaiwanAddresses.Key(a.Normalized ?? a.Raw)).OfType<string>().ToArray();
        var other = (profile.AddressLines ?? []).Select(TaiwanAddresses.Key).OfType<string>().ToArray();
        if (own.Length == 0 || other.Length == 0) return address;
        return own.Intersect(other).Any() ? "agree" : "conflict";
    }

    private static string WorkLevel(ScreenedSubject s, SourceProfile profile)
    {
        var employers = (s.Employments ?? []).Select(e => e.Organization).Where(SourceValues.IsOrganization).ToArray();
        var organizations = profile.Roles.Select(r => r.Organization).Where(SourceValues.IsOrganization).ToArray();
        var titles = profile.Roles.Select(r => SourceValues.NullIfPlaceholder(r.Title)).OfType<string>().ToArray();
        if (employers.Length > 0 && organizations.Length > 0)
            return employers.Intersect(organizations, StringComparer.OrdinalIgnoreCase).Any() ? "agree" : "conflict";
        if (SourceValues.NullIfPlaceholder(s.Title) is { } title && titles.Length > 0)
            return titles.Contains(title, StringComparer.OrdinalIgnoreCase) ? "agree" : "conflict";
        return "missing";
    }
}
