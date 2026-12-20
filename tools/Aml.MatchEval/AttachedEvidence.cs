using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static string ReviewCause(ScreenedSubject s, SourceProfile profile, LayerPair pair, DateOnly date)
    {
        var identity = pair.Identity;
        var bd = s.DateOfBirth;
        bool docAgrees = false, docDiffers = false;
        foreach (var own in IdentityDecisionPolicy.SearchDocuments(s))
            foreach (var other in profile.Documents ?? [])
            {
                if (own.IssuingCountryAmbiguous || other.IssuingCountryAmbiguous || !EvidenceBuilder.AreComparable(own, other) ||
                    DocumentNumbers.ComparableKey(own.Number, own.Type) is not { } x || DocumentNumbers.ComparableKey(other.Number, other.Type) is not { } y) continue;
                if (x == y) docAgrees = true; else docDiffers = true;
            }
        var validDates = profile.DatesOfBirth.Distinct().Where(d => d.IsRealDate(date)).ToArray();
        string birth = "missing";
        if (bd is { } valid && valid.IsRealDate(date) && validDates.Length > 0)
        {
            var nearest = validDates.OrderBy(d => Math.Abs(d.Year - valid.Year))
                .ThenByDescending(d => d.Month.HasValue && d.Month == valid.Month)
                .ThenByDescending(d => d.Day.HasValue && d.Day == valid.Day).First();
            int gap = Math.Abs(nearest.Year - valid.Year);
            bool partial = !valid.Day.HasValue || !nearest.Day.HasValue;
            birth = gap > 0 ? "different" :
                valid.Month.HasValue && nearest.Month.HasValue && valid.Month != nearest.Month ||
                valid.Day.HasValue && nearest.Day.HasValue && valid.Day != nearest.Day ? "within-year-different" :
                !valid.Month.HasValue || !nearest.Month.HasValue ? "year-agree" : partial ? "month-agree" : "day-agree";
        }
        string Level(EvidenceGroup group) => identity.Evidence.GetValueOrDefault(group)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Conflict => "different",
            _ => "missing"
        };
        var extra = identity.Evidence.Values.Where(e => e.Group is not (EvidenceGroup.Name or EvidenceGroup.Gender or EvidenceGroup.Nationality
            or EvidenceGroup.DateOfBirth or EvidenceGroup.Document or EvidenceGroup.Address or EvidenceGroup.Employment)).ToArray();
        bool extraDifference = extra.Any(e => e.Direction == Direction.Conflict || e.Status == ComparisonStatus.Conflict ||
            e.Detail is ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference or ReasonCodes.AgeDifferenceAtReport);
        bool otherConflict = identity.Evidence.Values.Any(e => e.Direction == Direction.Conflict &&
            e.Group is not (EvidenceGroup.Name or EvidenceGroup.DateOfBirth or EvidenceGroup.Gender or EvidenceGroup.Nationality or EvidenceGroup.Document or EvidenceGroup.Address)) ||
            identity.HardConflict is not (null or ReasonCodes.FullDobConflict or ReasonCodes.DobConflict or ReasonCodes.GenderConflict or ReasonCodes.NationalIdConflict or ReasonCodes.DocumentIdentityConflict);
        string extraLevel = extraDifference || otherConflict ? "conflict" : extra.Any(e => e.IsSupport) ? "agree" : "missing";
        string address = identity.Evidence.GetValueOrDefault(EvidenceGroup.Address)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Partial => "partial",
            ComparisonStatus.Conflict => "conflict",
            _ => "missing"
        };
        if (profile.AddressCountries.Contains("TW"))
        {
            var own = s.Addresses.Where(a => a.Country == "TW" && !a.Conflict)
                .Select(a => TaiwanAddresses.Key(a.Normalized ?? a.Raw)).OfType<string>().ToArray();
            var other = (profile.AddressLines ?? []).Select(TaiwanAddresses.Key).OfType<string>().ToArray();
            if (own.Length > 0 && other.Length > 0) address = own.Intersect(other).Any() ? "agree" : "conflict";
        }
        var employers = (s.Employments ?? []).Select(e => e.Organization).Where(SourceValues.IsOrganization).ToArray();
        var organizations = profile.Roles.Select(r => r.Organization).Where(SourceValues.IsOrganization).ToArray();
        var titles = profile.Roles.Select(r => SourceValues.NullIfPlaceholder(r.Title)).OfType<string>().ToArray();
        string work = "missing";
        if (employers.Length > 0 && organizations.Length > 0)
            work = employers.Intersect(organizations, StringComparer.OrdinalIgnoreCase).Any() ? "agree" : "conflict";
        else if (SourceValues.NullIfPlaceholder(s.Title) is { } title && titles.Length > 0)
            work = titles.Contains(title, StringComparer.OrdinalIgnoreCase) ? "agree" : "conflict";
        string[] fields = [birth, Level(EvidenceGroup.Gender), Level(EvidenceGroup.Nationality), docAgrees ? "agree" : docDiffers ? "different" : "missing",
            address, work, extraLevel];
        bool differs = fields.Any(f => f is "different" or "within-year-different" or "conflict");
        bool nameDiffers = identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Status == ComparisonStatus.Conflict ||
            pair.NameDiffers;
        bool agrees = !differs && !nameDiffers && pair.Strict == StrictGrade.SameName && fields.Any(f => f != "missing") &&
            fields.All(f => f is "missing" or "agree" || f.EndsWith("-agree", StringComparison.Ordinal));
        string cause;
        if (fields.All(f => f == "missing"))
        {
            List<string> missing = [];
            void Side(string field, bool bank, bool listed)
            {
                if (!bank) missing.Add(field + "-customer");
                if (!listed) missing.Add(field + "-profile");
            }
            Side("dob", bd is { } d && d.IsRealDate(date), validDates.Length > 0);
            Side("gender", s.Gender is Gender.Male or Gender.Female, profile.Gender is Gender.Male or Gender.Female);
            Side("nationality", s.Nationalities.Count > 0, profile.Citizenship.Count > 0);
            cause = "3-name-only/" + string.Join("+", missing);
        }
        else if (bd is { } d && d.IsRealDate(date) && validDates.Length > 0 && (!d.Day.HasValue || validDates.All(b => !b.Day.HasValue)))
            cause = "4-partial-birth/" + (d.Month.HasValue && validDates.Any(b => b.Month.HasValue) ? "month" : "year");
        else if (agrees) cause = "5-agreement/" + (identity.ReasonCodes.Contains("COMMON_NAME_NO_DIRECT_MATCH") ? "common-name" :
            birth != "day-agree" ? "no-full-date" : "policy");
        else if ((differs || nameDiffers) && identity.HardConflict == null) cause = "6-disagreement";
        else cause = "7-other/" + string.Join("+", identity.ReasonCodes.Order(StringComparer.Ordinal));
        return cause;
    }
}
