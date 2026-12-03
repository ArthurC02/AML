using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal sealed record ThirdPair(string Key, int Truth, bool Own, bool DocumentMatch, string Direct, double E, double OriginalNameE,
    double BestE, double Posterior, int Protect, int Missing, bool ChangedName, bool FaintOnly, bool Merged, string Birth, string Document, string Address = "missing", string Work = "missing");

internal sealed class ThirdEvidence(JsonElement cfg, JsonElement settings, LayerScreen.ThirdNames names, double prior)
{
    private readonly LayerFormula stated = new(cfg);
    private readonly double population = cfg.GetProperty("formula").GetProperty("population").GetDouble();
    private readonly JsonElement shares = settings.GetProperty("patternShares");

    private readonly double[] cumulativeNameM = NameProbabilities(cfg);

    private static double[] NameProbabilities(JsonElement cfg)
    {
        string[] levels = ["unrelated", "alias", "near", "reading", "variant", "exact"];
        var fields = cfg.GetProperty("formula").GetProperty("fields").GetProperty("name");
        var mass = levels.Select(level => fields.GetProperty(level)[0].GetDouble()).ToArray();
        for (int g = 4; g >= 2; g--) mass[g] += mass[g + 1];
        return mass;
    }

    private static string Birth(FunnelQuery q, SourceProfile p, DateOnly date)
    {
        if (q.Subject.DateOfBirth is not { Month: int month, Day: int day } a || !a.IsRealDate(date)) return "";
        var dates = p.DatesOfBirth.Where(b => b.Month.HasValue && b.Day.HasValue && b.IsRealDate(date)).ToArray();
        if (dates.Contains(a)) return "";
        if (dates.Any(b => Math.Abs(b.Year - a.Year) == 11 && b.Day == day && b.Month == month)) return "roc";
        if (dates.Any(b => b.Year == a.Year && b.Month == day && b.Day == month)) return "swap";
        string key = $"{a.Year:D4}{month:D2}{day:D2}";
        return dates.Any(b => key.Zip($"{b.Year:D4}{b.Month:D2}{b.Day:D2}").Count(x => x.First != x.Second) == 1) ? "digit" : "";
    }

    private static string DocumentPattern(FunnelQuery q, SourceProfile p)
    {
        foreach (var a in IdentityDecisionPolicy.SearchDocuments(q.Subject))
            foreach (var b in p.Documents ?? [])
            {
                if (a.IssuingCountryAmbiguous || b.IssuingCountryAmbiguous || !EvidenceBuilder.AreComparable(a, b) ||
                    DocumentNumbers.ComparableKey(a.Number, a.Type) is not { } first ||
                    DocumentNumbers.ComparableKey(b.Number, b.Type) is not { } second || first == second) continue;
                if (a.Type == "PASSPORT") return "passport";
                if (a.Type?.Contains("NATIONAL_ID", StringComparison.Ordinal) == true &&
                    (p.OtherIdentifiers ?? []).Any(i => DocumentNumbers.ComparableKey(i.Number, a.Type) == first &&
                    (i.Label.Equals("Former national ID", StringComparison.OrdinalIgnoreCase) ||
                     i.Label.Equals("Previous national ID", StringComparison.OrdinalIgnoreCase)))) return "nationalReissue";
            }
        return "";
    }

    internal ThirdPair Read(FunnelQuery q, SourceProfile profile, LayerPair pair, LayerObservation row, int truth, bool own, DateOnly date)
    {
        // The product treats a shared address without a time period as neutral. Here only the experiment
        // weighs the observable keyed address. A move is possible, so disagreement is never a direct rejection.
        if (profile.AddressCountries.Contains("TW"))
        {
            var subjectKeys = q.Subject.Addresses.Where(a => a.Country == "TW" && !a.Conflict)
                .Select(a => TaiwanAddresses.Key(a.Normalized ?? a.Raw)).OfType<string>().ToArray();
            var profileKeys = (profile.AddressLines ?? []).Select(TaiwanAddresses.Key).OfType<string>().ToArray();
            if (subjectKeys.Length > 0 && profileKeys.Length > 0)
                row = row with { Levels = Replace(row.Levels, 5, subjectKeys.Intersect(profileKeys).Any() ? "agree" : "conflict") };
        }
        string birth = Birth(q, profile, date), doc = pair.Levels[4] == "agree" ? "" : DocumentPattern(q, profile);
        double e = population, original = population, best = population;
        int protect = (pair.Document || pair.Levels[4] == "agree" ? 1 : 0) |
            (q.Subject.DateOfBirth is { Day: not null } d && d.IsRealDate(date) && profile.DatesOfBirth.Contains(d) ? 2 : 0) | (pair.Grade >= 3 ? 4 : 0);
        int missing = ((protect & 2) == 0 && !(q.Subject.DateOfBirth is { Day: not null } && profile.DatesOfBirth.Any(b => b.Day.HasValue)) ? 1 : 0) |
            (row.Levels[2] == "missing" ? 2 : 0) | (row.Levels[3] == "missing" ? 4 : 0) |
            (row.NameFrequency >= settings.GetProperty("commonNameShare").GetDouble() ? 8 : 0);
        for (int f = 0; f < row.Levels.Length; f++)
        {
            var (m, u, conflict) = stated.StatedField(f, row);
            string level = row.Levels[f];
            string pattern = f == 1 ? birth : f == 4 ? doc : "";
            if (pattern.Length > 0 || conflict && f is 1 or 4)
            {
                var baseRates = cfg.GetProperty("formula").GetProperty("fields").GetProperty(f == 1 ? "birth" : "document").GetProperty("conflict");
                m = baseRates[0].GetDouble();
                u = stated.StatedField(f, row with { Levels = Replace(row.Levels, f, "conflict") }).U;
                string[] patterns = f == 1 ? ["roc", "swap", "digit"] : ["passport", "nationalReissue"];
                m *= pattern.Length > 0 ? shares.GetProperty(pattern)[0].GetDouble() : 1 - patterns.Sum(k => shares.GetProperty(k)[0].GetDouble());
                u *= pattern.Length > 0 ? shares.GetProperty(pattern)[1].GetDouble() : 1 - patterns.Sum(k => shares.GetProperty(k)[1].GetDouble());
                conflict = true;
            }
            original *= conflict ? 1 / m : u;
            if (f == 0 && pair.Grade is >= 2 and <= 4)
            {
                if (row.HanRoute && Aml.Core.NameStatistics.NameFrequencyProfiles.Taiwan.Qualifies(pair.CustomerName))
                    u = names.Mass(pair.CustomerName, pair.Grade);
                else
                    u = Math.Min(.5, row.NameFrequency * (pair.Grade == 4 ? 2 : pair.Grade == 3 ? 8 : 64));
                m = cumulativeNameM[pair.Grade];
            }
            e *= conflict ? 1 / m : u;
            if (level != "missing" || pattern.Length > 0)
            {
                string attainable = f == 0 ? "exact" : f == 1 && (missing & 1) != 0 ?
                    (q.Subject.DateOfBirth?.Month != null && profile.DatesOfBirth.Any(b => b.Month.HasValue) ? "month" : "year") : "agree";
                // The final channel encodes adverse evidence only; removing a conflict supplies no positive field.
                if (f != 6) best *= Math.Min(conflict ? 1 / m : u, stated.StatedField(f, row with { Levels = Replace(row.Levels, f, attainable) }).U);
            }
        }
        var organizations = (q.Subject.Employments ?? []).Select(x => x.Organization).Where(SourceValues.IsOrganization).ToArray();
        var profileOrganizations = profile.Roles.Select(r => r.Organization).Where(SourceValues.IsOrganization).ToArray();
        var titles = profile.Roles.Select(r => SourceValues.NullIfPlaceholder(r.Title)).OfType<string>().ToArray();
        string work = "missing";
        if (organizations.Length > 0 && profileOrganizations.Length > 0)
            Work("employer", organizations.Intersect(profileOrganizations, StringComparer.OrdinalIgnoreCase).Any());
        else if (SourceValues.NullIfPlaceholder(q.Subject.Title) is { } title && titles.Length > 0)
            Work("title", titles.Contains(title, StringComparer.OrdinalIgnoreCase));

        void Work(string field, bool agree)
        {
            var rates = settings.GetProperty("workEvidence").GetProperty(field);
            double m = rates[0].GetDouble(), u = rates[1].GetDouble();
            double scale = agree ? u : 1 / (1 - m);
            e *= scale;
            original *= scale;
            best *= u;
            work = field + (agree ? "-agree" : "-conflict");
        }
        double odds = prior / (1 - prior) * population / e;
        return new(pair.Key, truth, own, pair.Direct == "MATCH" && pair.Document, pair.NameBirth ? "MATCH" : pair.Direct, e, original, best, odds / (1 + odds),
            protect, missing, pair.Grade < 5, pair.Grade is 1 or 2 && work == "missing" && row.Levels.Skip(1).All(l => l == "missing"), pair.Diverted == "MERGED_PROFILE_EVIDENCE", birth, doc, row.Levels[5], work);
    }

    private static string[] Replace(string[] levels, int i, string value)
    {
        var copy = (string[])levels.Clone();
        copy[i] = value;
        return copy;
    }
}
